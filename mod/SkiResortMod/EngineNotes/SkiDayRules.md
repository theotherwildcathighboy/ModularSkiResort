# SkiDayRules: Burst-callable pure rules, overload families and the trip model

## Why the file is pure

- `SkiDayLimit` is declared at top level (outside the class). Gate rule R17 compares it with `bindings.ts` `SKI_DAY_LIMIT`
  (check-bundle `ENUM_PAIRS`, and `SkiResortMod.csproj` lists this file in `SkiUiInput`), so its literal values never change.
- The file uses only `using System;` and `using Unity.Mathematics;`, plus `EntityRef` (never `Entity`) and `SkiCatalog` consts (compile-time
  literals: Burst sees numbers, never a `SkiCatalog.Lodges[...]` row read here). Every method is static, allocation-free and
  Burst-callable (`SkiDaySystem`'s jobs call it). It uses no managed type, no string and no exception.
- net48 traps (the mod build is the API gate): do not use `Math.Clamp`, `MathF`, `double.IsFinite` or `Span<T>`. Use `math.*` instead
  (`math.isfinite`, `math.clamp`, `math.floor`).
- Per-tier numbers reach the Burst jobs as `LodgeJob` / `AreaJob` fields filled on the main thread. This file reads only consts.

## Overload families

Old signatures stay bit-identical to the new one called with today's arguments (`SkiDayTests` section Y):

- `LodgeFacts.NoRoadNeeded` (false = road required): a mountain lodge (`LodgeRoadRule.Mountain`), or a road-optional lodge off-road on a
  cat track chain (`LodgeSupplyRule.NoRoadNeeded`, per building), passes `CheckLodge` without a road.
- `PriceFactor(price, tolerance)`: the lodge's `PriceTolerance` is added to the full-price threshold (mid 20, luxury 40).
  `PriceFactor(price)` = `PriceFactor(price, 0)`. `PriceFactor(price, tolerance, worth)` stretches the curve with the worth of a day (`SkiWorthRules`).
- `Capacity(runs, lodgeCapacity, targetLodges, powder, out limit)`: the lodge side is the passing lodges' summed per-tier capacity
  (A-frame 360, hut 200, mid 720, summit 480, grand 1,080). The old `(runs, n, ...)` = `(runs, 360 n, n, ...)`. The limit is Lodges
  when no target (road) lodge passes.
- `Chance(..., price, priceTolerance, schoolFactor, confidence, knobs)`: residents x `schoolFactor` (`SchoolRule`, 1.2 while the
  school is active with a counted green run or cat track, Result.SchoolRunCounted) outside the cap like W and P. Tourists ignore it. The old signature =
  `(..., price, 0, 1.0, ...)`.

## The draw

The game thins out leisure in a large city for its traffic (CitizenBehaviorSystem.cs:528, `LetThroughPct`). Up to about 15,600 people it
keeps 80 percent of the tries. At 286,700 it keeps 19 percent. So the ski days of a large city hardly grow with it. The chance also never read the size of
the hill: room only stops guests.

`Draw` = min(80 / let through, free room / 300), at least 1. It multiplies a resident's chance, after every other factor (`WithDraw`).

- Free room (`FreeRoom`) = `FullDayRoom` (everything open, no parking) minus the tourist guests of one day. That is an average day of last month,
  or today when it has more already. A mod for longer months has several days in a month (`DaysPerMonth`).
- Exactly 1 in a town that keeps its 80 percent. Also at a hill with room for 360 guests or fewer (one lift and an A-frame).
- A chance it raises ends at 80 percent. A draw of 1 returns the same double.
- Above 1, `DrawPlaces` is the top: the free room minus the residents on the way or at the hill now. A failed trip and a guest who went home
  give their place back, so a second shift can come. At 0 the draw is 1 (`DrawNow`), and the chance without it stays. So a city never gets fewer guests
  than without the draw. The room at once (`HasRoom`) still counts on top.
- Two areas that both stand at 80 percent: the higher attraction wins, not the shorter way. All other ties stay as they were (`IsBetter`).
- Tourists have no draw. The game does not thin them out.
- The constants are `DrawLetThroughMax`, `DrawRoomStep`, `DrawMinRoom` and `DrawChanceTop`, all in `SkiDayRules`.

## Trip model

The fit check reads `TripHours`: a fixed part + km x 1.3 / speed. Both parts are learned, per area and travel class (`FitTrip`).
Walking to the stop and waiting there do not grow with the distance. Old Tappan measured 7.4 hours by transit, and 4.8 of them were walks and
waits. A line through zero cannot show that. Then near guests make far ones look too slow, only near ones are sent, and the reach shrinks.

One guest is one lesson:
- An arrival, also a late one: his hours (`LearnTrip`).
- A guest who failed on the road: at least the hours until then (`LearnTripBound`). It counts only when that is longer than expected.
- A guest still on the road longer than expected: the hours so far (`CountOnRoad`). `ResolveJob` adds these up new at every pass and never
  keeps them. So the first slow guests of a day stop the next ones, and the lesson of the ended trip takes their place.

`FitTrip` is a least-squares line. It works on sums, so no guest is kept.
- The start values hold it. The fixed part starts at 0 with the weight of 2 guests. The speed starts at walk 0.3, car 2.2 and no car 1.2 km
  per game hour. Without a lesson the trip time is the same double as before.
- The start speed weighs more (`TripStartSpread`). A few guests move the fixed part, and only many near and far guests move the speed.
- Older days fade as today's guests come in: 3 / (3 + today's guests). A new day starts with them as 16 guests at most.
- The line shows the typical trip, not the slowest one. The two hours on the hill are the margin.

Guests without a car who go to a lodge with a line stop near it have counts of their own (`LineArrived`, `LineTripsToday`).
`LineConfidence` and `LineTripHours` read them. A new line is not judged by the failures from before it. The counts stay when the line is deleted.
So a line drawn again gets no fresh trust. A day without such guests leaves them as they are.
- They start at trust 0.5 instead of 0.1. 16 failed trips in a row bring it to 0.1.
- A fixed part of 4 hours and a ride at 1.5 km per game hour. In 39 readings of two cities the learned fixed part had a median of 4.2 hours.
  Trips of 1.5 and 3 km took a median of 5.9 and 6.9 hours in the city with a subway. The start gives 5.3 and 6.6.
- The start takes 8 hours at most (`StartLineMost`). So the first guests of a home at the far end of the reach still try the line. The limit fades
  as trips teach (`LineStartShare`), so a learned long trip counts in full. With a closing before 15:00 the farthest homes still do not fit.
- A claim remembers which of the two it was made with (`SkiDayClaim.Line`). Its outcome, its lesson and its expected hours all use that.

`SkiDayTargets.Pick` compares the nearest road lodge with the nearest stop, for every guest with both in reach. No stop is a target now: the
coach takes no people yet, and step A gives each working stop the verdict `NoBusRun`. So the nearest road lodge wins. With a stop as a target:
- The number compared is the hours over the trust, so the hours for each guest who arrives. A quick way on which 1 in 10 guests arrives does not win.
- The depot's hours are the way there, the wait, the coach ride up and the ride back (`CoachDayHours`).
- Without a car and beyond 900 m, the longer of `TripHours` and `LineTripHours` counts. The plain start of 1.2 km per game hour is far too fast.
- The fit check of a depot claim reads the way to the depot alone. No coach carries guests yet, and a guest at the depot skis at once.
  `CoachRidesRun` adds the wait and both rides once it does (`CoachFitHours`).
- When the winner does not fit into the day and the other does, the guest takes the other. Its honest hours have to fit, not the plain start.
  A lodge by car then needs a parking space.

The pass sale rates a home without a car by `LineConfidence` when its nearest lodge has a line stop (`SaleConfidence`). `LineStopJob` also
looks at the lodges that are closed for the summer, because the sale runs then.

The day of the lessons runs from 05:00 to 05:00 (`LearnDayKey`). A night hill closes at 22:00, and late guests are watched until 04:00.

The way back (`EndTripDay`, once a day): arrivals teach the better traffic by themselves. A trip time so long that nobody is sent teaches
nothing. So a day that refused guests for time and taught by fewer than 8 trusts the older days less. With no guest on the road, a quarter
of their weight is left. In summer nothing moves.

`SkiDayTests` runs ten days offline (`TenDays`): a fixed part of 1 and of 4.5 hours, traffic that gets worse and better again. It also has
8 guests a day with 1 in 20 lost, and a village with a far suburb. The same days must fail with a line through zero and without the way back.

`SpeedKmPerHour` is the plain speed of the arrivals. Only the logs read it.

A load starts at the start values again (nothing is saved). The first morning after a load can still send guests who are too late.

The claims start at 05:00 and not earlier. The hour is also the start of the ledger day, of the lights and of the morning tilt. A few
guests also arrive before the lifts open already.

The measure helpers at the end of the class are measure and text only. They are:
- distance bands,
- the mode seen,
- why a decision did not fit,
- the [area] log keys,
- `HillClosedForCount`, `ClosingEdgeOf`, `MiddayRearmDue`, `DoneDayOf`, `CostDayEnded`.

`Advance`'s closedShort overload closes a partial month when a jump lands a month later.

## Reach causes (T249)

The hub row "Guest cars not arriving" (`UpdateCannotReach`) now names a cause. The data was in the measure blocks only.

- `ReachCauseOf` sorts one failed claim, first match:
  1. NoRoute: the walker carried `Divert{PathFailed}` at the start. Vanilla sets that divert when the trip's pathfind returned an
     empty path (TripNeededSystem.cs:1562, :683-686, decompile 1.6.4f1). Verified by code read.
  2. NeverLeft: never departed, or departed with `MoveFrame` 0 (the walker never moved off).
  3. Stuck: moved off, and the walker or the lead vehicle showed PathOwner Failed or Stuck. UNVERIFIED mapping. The marker is
     transient, and it joins "lost its path" with "stuck in traffic". So the tip names both.
  4. OutOfTime: moved off, no path marker, and the deadline passed (outcome Expired).
  5. None: gone or retargeted after moving off with no marker (the guest changed plans). No cause is claimed.
- `RecordCause` adds 1 to the cause. `RecordOutcome` fades the four counters with `Arrived` and `Failed` (x 0.975 per outcome). So the
  causes use the same window as the trigger (`RecentConfidence`).
- `Confidence`, the factor on every chance, has its own counters `DaysArrived` and `DaysFailed`. They do not fade within a day. At 05:00 `EndTripDay`
  scales the older days down to as many guests as ended that day, 40 to 400. Then it adds the day. Both together go on as 400 at most. So a large hill remembers about two days. A hill with 8 guests a day remembers
  about 40 guests. A fade per outcome let the last trips of a day decide, and those are the ones that ran out of time.
- `DominantCause`: the largest counter wins. It must be at least 5 and at least half of the faded `Failed`. Else None, and the hub shows
  the plain tip.
- The counters are on `ClassTrack`, in memory only. Nothing is saved. A load starts them at 0, as it does the trigger.
- The row's `Detail` carries the cause (hub contract 55). The `[reach]` log line prints the four counters and the cause.
