# PatrolSweepRules: the rules of the ski patrol sweep at closing

`SkiPatrolSweepSystem` applies these rules. The carrier side is `SkiCarrierSystem.Patrol.cs`. The tests are `PatrolSweepTests` (PS-*) in
`tests/LiftBatch`. Nothing here is saved. The file is pure: it uses only `System`, `System.Collections.Generic`, `Unity.Mathematics` and
`SkiLiftDayRules`.

## Who the patrollers are

- The patrol buildings have no `Workplace`. Their jobs ride on the area's carrier (the Welcome Sign or the carrier road lodge,
  `MountainJobsRules`).
- "Patrollers" are attribution. They are the P staff of the carrier with the lowest `RankOf`. P is the sum of `SignJobs` of the area's live
  patrol buildings.
- First choice: staff on duty at the call (at the workplace, `TravelPurpose` Working, nothing else going on: `OnDuty`). Second choice, when
  fewer than P are on duty: patrol staff at home and idle (`CalledIn`).
- The sweep is the vanilla clock-out plus one vanilla trip. The system removes `TravelPurpose` Working (what the shift-end job of
  `WorkerSystem` does) and adds one `TripNeeded` to a building at the lift's base. Nothing else on the citizen changes. Job, home and pay
  stay (`PayWageSystem` reads `Worker` only).

## Order in time

- A ride up takes game hours (1,284 m at 2.5 m/s is 2.82 h), so the order is in ride terms.
- `LastPublicArrival`: the last public skier reaches a top. `MayBoard`: no day rider boards after the closing, and none whose ride ends
  later than the closing plus `LastRideGraceFrames`.
- `SweepStartAt` is one frame later, over every lift whose top offers the same trails.
- `BoardAt` = `SweepStartAt` minus the patroller's own shortest ride. A patroller boards ahead of the public line (the custody core seats a
  patroller first) and reaches the top at `SweepStartAt` or later. It skis at `SweepSpeedMps`, never faster than the slowest skier
  (`PS-SPEED`), so no skier is behind the sweep on its trail.
- On a long lift a patroller may board before the closing. On a short lift it boards after the closing. The lift then loads patrollers only,
  because day riders stop at `MayBoard`.
- The day resets at `ResetHour` (04:00), not at midnight. A midnight reset would drop a patroller in the middle of its descent.

## Cap on boarding

- A patroller boards by `BoardEnd`. This is the later of its `BoardAt` and the end of its own hidden walk to the line, plus
  `BoardWindowHours`. It is never past `LastBoard`. Otherwise it goes back to vanilla.
- `LastBoard` is the closing plus `LapEndHours`, less the ride up. A patroller not at its lift by then goes back to vanilla.
- The window cannot start at the call. The trip to the target and the hidden walk to the line take game hours (a 300 m walk is one game
  hour).
- A lap starts only when it ends by the closing plus `LapEndHours`. At the closing plus `HardEndHours`, every patroller still out finishes
  as a plain rider.

## Call time

- `CallHourOf`: `CallLeadHours` before the first patrol boarding of the area (the longest ride of its lifts sets it). It is never earlier
  than `MaxCallLeadHours` and never later than `CallLeadHours` before the closing (sunset, or 22:00 with an open night run).
- The call also comes `NeedHourOf` before each planned lift's `LastBoard`. `NeedHourOf` adds `ReadySlackHours`, the move from the target to
  the loading point and the trip allowance. It is never earlier than `MaxWalkCallLeadHours` before the closing (`CallHourFor`).
- A night close at 22:00 calls at about 20:10. That is after the day shifts end (15:00 to 17:00), so the called-in staff come from home. The
  Welcome Sign carries day shifts only. A close at sunset calls while most of the day shift is on duty (`PS-DAY`). The roster hour of each
  caller follows the `RosterCallHour` and `RosterHour` rules below.

## Reaching the lift

- A trip can only reach a road lodge or the Welcome Sign. That target can lie more than 1 km from a loading point.
- The hidden move from the target to the line goes at the patrol pace (`PatrolMoveMps`, 20 km/h, `MoveFrames`). Without it the vanilla walk
  (304 m per game hour) outlasts the call window.
- Called-in staff are ranked by the distance from home to the carrier (`HomeRank`, nearest first). They get vanilla's own car reservation
  before the trip, as `WorkerSystem` does for the commute. A citizen at home without it holds no car and travels on foot, by taxi or by
  transit only (`TripNeededSystem.cs:1123-1183`). All `File.cs:line` citations in this note are from decompile 1.7.0f1.
- Walk speed in game time: the vanilla walk is 6 km/h (`HumanPrefab.cs:14,43`). A move is 1/60 s per frame (`HumanMoveSystem.cs:343` with a
  time step of 4/15 s per 16-frame update, `:767`). A game hour is 10,923 frames (`TimeSystem.cs:18`). So 304 m take one game hour, and 1.5
  km take about 5 game hours.
- A trip from home goes by car only when the caller keeps one. `TripNeededSystem.cs:1128` covers pedestrian, taxi and transit. `:1169`
  covers the car with a `CarKeeper`. Vanilla's reservation gives one only from a free household car (`CitizenBehaviorSystem.cs:89-110`,
  `HouseholdBehaviorSystem.cs:490-506`).
- A car counts for the plan only when it is parked within `CarNearHomeM` of the home (`CarCounts`). `TripNeededSystem.cs:1169-1188` starts
  the car trip at the parked lane.
- A kept car adds the car's methods. Vanilla's pathfinder still picks the cheapest path by the citizen's weights (time, money, comfort:
  `CitizenUtils.cs:81-89`), and a full lot offers no space (`PathUtils.cs:1204`). So a car near home does not decide the mode. The caller's
  own path (the `PathElement` buffer of its creature at the departure) does: `PathDrives`. A caller planned with a car whose path holds no
  car or parking lane is planned again on foot (`CallerTripHours` without the car). It is replaced at once when that plan is late.
- A caller from home is called for its slowest plausible mode, on foot (`CallerCallHour`), whatever its car promises. The pick and its rank
  keep its plausible trip. A car seen at the roster is no promise.
- A caller planned with its car that keeps no parked car after vanilla's reservation is planned on foot at its send. A free staff member who
  can still make it goes instead when that walk is late (`SendCarOf`).
- A caller seen in a car or taxi is checked once at `DriverLateShare` times its allowance (`DriverLate`). That check writes one `[mode]`
  line with what its car did, and asks for a replacement.

## Trip allowance and roster

- The allowance of a called-in trip is the city's own. `TripMemory` keeps two things. The first is the door-to-arrival time of the ski-day
  guests (the SkiDays `[trips]` cells, the last `GuestDaysKept` finished days and today, each cell mean capped at `TripCapHours`). The
  second is the called-in trips of the patrol. A trip not yet at its target counts `TripMargin` times its hours so far.
- `TripAllowance` = max(`TripMargin` x the guests' mean, the slowest patrol trip), within [`TripFloorHours`, `TripCapHours`]. Before
  anything is measured it is `TripCapHours`.
- A called-in trip feeds the allowance only when its patroller stood in line by the plan's ready time (`InTime`: `LastBoard` minus
  `ReadySlackHours`). A late trip is counted for the log only (`TripMemory.PatrolLate`). Without this rule the patrol's own late trips
  ratchet the allowance up.
- One area call at that allowance serves every called-in pick (`NeedHourOf` with the allowance: the worst case, not a per-home time).
- `RosterCallHour`: the roster comes no later than just before the earliest end of the day shift when the area closes after it. The roster
  then finds today's whole day shift on duty (the transit-free path). It also runs no later than the walker roster (`RosterHour`,
  `WalkerRosterHourOf`: 14:00, the walk cap of the 22:00 closing). So the own walk call of each caller (`CallerCallHour`) is not held later.
  The pick rules keep the `RosterCallHour` roster. `PredictedLate`, the on-duty sends and the call of an open slot never come before it.
- An on-duty pick leaves for its line at the call of its lift, or just before its own shift ends (`DutyDueHour`, the vanilla shift end). So
  it never goes home first. Called-in picks are the fallback for the rest.
- One standby: `StandbyCount` more called-in picks per called-in pick (the next nearest homes), sent with it to the same target. The first
  arrivals take the lifts. At its target a called-in patroller takes its own lift when that lift still needs one. Otherwise it takes the
  lift at the same target that needs one with the earliest `LastBoard` it can still reach (`ChooseLift`). When no lift there needs one, it
  stands down and its vanilla trip goes on.
- A called-in pick is replaced once in three cases. Its trip was dropped, or it is still at home `StuckHomeHours` after the call, or it is
  clearly behind at its check (`ClearlyBehind`). The replacement is the next free staff member who can still reach the line
  (`CanStillReach`). The limit is the area's patrol jobs a day.
- A caller predicted late (`PredictedLate`) is not picked. A caller is planned with `CallerTripHours`, ranked by `CallerRank` and called by
  its own `NeedHourOf`.
- Shifts do not add staff on duty. Vanilla's work-day draw (`WorkerSystem.IsTodayOffDay`, `WorkerSystem.cs:371-380`,
  `CitizenBehaviorSystem.cs:874`) sends a worker to work on about min(40, 100 / sqrt(0.0004 x population)) + 1 percent of the days. The
  shift does not matter. An evening shift moves staff in time only (`PS-SHIFT`). The roster also takes on-duty staff at each send, so an
  evening-shift worker at work then goes instead of a pick from home. The open slots below change this rule while a slot waits.

## Open slots

- A slot is open when the shift roster predicts every caller at home late for it (`PredictedLate`).
- The first try of an open slot comes at the shift roster. It never comes after the call of the slot (`OpenSlotTryHour`). This try
  takes on-duty staff only (`OpenSlotFirstTryOnDuty`). The day shift is still at work then.
- The first try runs only when the shift roster comes after the roster itself (the walker roster). When both are the same hour, the
  roster took every staff member on duty, so a try then cannot find anyone. The slot then goes straight to its own call.
- A slot filled before its own call can lose its staff member before the send. The slot then keeps its own call and the full search.
  It is not a replacement at that hour.
- When nobody free on duty can take the slot, the slot keeps its own call. At that call the full search runs. It takes on-duty staff
  first, then a caller from home who can still make it.
- The late roster (`LateRosterOf`): a staff member comes to work after the roster. At the next send of a pick from home, it fills a
  waiting open slot when it can still reach that line. The slot with the earliest `LastBoard` comes first (`OpenSlotFor`). The pick from
  home still goes.
- While an open slot waits, the late roster makes no swap. When no open slot waits, the staff member on duty goes instead of the pick from
  home.
- The field case: one staff member came to work at 13:41, and its shift ended at 16:00. The swap put it on a lift that a caller from home
  could reach. Three open slots of a far lift (a move of 1173 m) got their only try at their call, 17:26. The day shift was at home then.
  Every home was too far for a walk. `LiftBatch` PS107-OPEN replays this night.

## The call after a load

- After a load the ski-day passes run on a held score first. The attractiveness first write waits for the snow and the ratings (the
  SkiDays `[area]` line "waiting for its first score"). A held or missing score reads "no night run" (`NightRunOpen` = known and
  `NightRunsCounted` > 0).
- Before this rule a plan made in that time took the 16:30 closing on a night-run day. With nothing measured the allowance was the cap
  (6 h). So the call hour of the trips was 09:30, before the load. The phase read Call at once. `CallPlan` froze the 16:30 closing for
  the day.
- Seen on Corwen: a load at 12:36 called at 12:37 with "closing 16:30" and "trip allowance 6.00 h". It picked 1 of 6. The other 5 read
  "from home could not with 6.00 h". The same area closed at 21:00 before the save.
- The code before the walker roster did the same. Its call was the shift roster, also 09:30 (`LiftBatch` PS106-LOAD replays both).
- `PlanHeld`: no plan and no call until the night-run state of the area is known since the load. `SkiDaySystem.TryNightRunKnown` tells
  it: a ski-day pass on a known, released score. An area already called keeps its closing.
- `UnmeasuredAllowance`: a plan from nothing measured uses the largest allowance in [`TripFloorHours`, `TripCapHours`] whose call
  (`PlanCallHourOf`) is not yet past. A call due within `PlanSlackHours` (one game minute) still counts as ahead.
- So a morning plan keeps the cap as before. This holds for a morning load and for the first day of every session, because the memory is
  forgotten at a load. A midday load gets as much margin as still fits. Only when even the call of the floor is past does the plan use the
  floor. A larger allowance never moves the call into the past.
- The memory refills slowly after a midday load: 15 ski-day trips sent and 1 arrived from 12:35 to 14:07. Most sends of a day go before
  11:00. So a plan does not wait for a measurement.
- On Corwen (`LiftBatch` PS106-LOAD): a night-run area loaded at 08:00 or 12:36 calls at 13:00 with the cap. A day-close area loaded at
  08:00 calls at 09:30 with the cap, at 12:36 it calls at 12:39 with 2.85 h. A load at 14:00 calls at 14:03 with the floor.
- `TripAllowance` takes the unmeasured value as one input. `TripMemory.Text` names it in the `[call]` line.
- The `[call]` line names only a wait that delayed the call (`DelayedWaitFrom`): the held passes at or after the call hour of the plan.
  A morning load before a 13:00 call names no wait. The passes held while the load settled are named too. The waits clear at the day's
  reset, so a load after the closing does not name its wait on the next day.
- A load shortly before a 16:30 closing: when the hold ends before the closing, the plan and the call follow at once (PS106-HOLD). When the
  hold ends after a day closing, that day has no sweep. The rules before this round called at once with an unknown closing.

## Spread and share

- Spread: the patrollers go to the lifts whose tops offer open trails, over the trail ids. First one per group of lifts whose tops share
  trails (most distinct trails first). The rest go to the lift with the most trails nobody is planned for. A lift never gets more patrollers
  than it has trails, and the area never more than its distinct trails.
- At a top, `NextTrail` gives the hardest unswept open trail (band, then length, then id). A claimed, swept or closed trail is never given.
- `HandOutTrail` takes first a trail no other top with patrollers still coming offers. Then it takes the shared trail that the fewest of
  them can reach (`OthersComing`), then the hardest.
- A patroller may find every trail at its top swept or claimed. It then descends toward a lift whose top has a trail left for nobody
  (`DescentToward`). `AnotherLap` takes it up there.
- At the end of a trail, `AnotherLap` sends the patroller up again. This holds while the lift at the bottom has an unswept open trail at its
  top. The limits are `MaxTrailsPerPatroller` and the lap cap.
- Trails nobody reached stay unswept. When trails outnumber the laps of the sweep, the head count of the patrol is the share. A lap on a
  long lift costs hours.

## Closed trails and closed hills

- A trail counts as open only while the carrier lists it, its snow holds it open and its hill is open (`TrailOpenNow`).
- At the summary an unswept trail that is not open counts as closed since the call (`SummaryState`).
- A hill that closed since the call (the published state of `LiftClosedRule`) ends the day's sweep. Patrollers in line leave, those on their
  way stand down, no further send happens and no chirp comes (`SweepFlagAfter`).
