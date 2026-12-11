# SkiPatrolSweepSystem: the patrol sweep at closing, step by step

At the closing of each ski area, the citizens who work the patrol jobs of the area ride up behind the last skier. They ski the last run down
each open trail. The pure rules are in `PatrolSweepRules` (see `PatrolSweepRules.md` for the timing, roster and allowance rules). The
custody side is `SkiRiderSystem.Patrol.cs` (the line) and `SkiCarrierSystem.Patrol.cs` (the trail).

## Phase, thread and save

- The system runs in `Modification4B`, before `SkiRiderSystem` (`Mod.cs`). The line seat (`Board`) is a structural write of the custody
  core. It must land in the phase of the arrival intercept.
- Main thread, `EntityManager`. One pass per `PassFrames` simulation frames. At most ONE structural write per pass (a clock-out or a take).
  The cost of a pass is measured. Passes over `PassBudgetMs` are counted (the `[sweep]` line and `patrol read`).
- Nothing is saved. A load forgets the day. An adopted patroller is a plain non-day rider.

## Steps of a day

- **call**: in the Call phase (`PatrolSweepRules.CallHourOf`), once per area and day, SLICED. One unit of work runs per pass: the plan, the
  open runs of one lift top, the staff pick, or one clock-out. The inputs are these. First, the patrol jobs P (`SignJobs` of the live,
  active patrol buildings of the area). Second, the lifts whose tops offer open trails (the sign of the lift in `SkiLiftChargeSystem`,
  `SkiRiderSystem.PatrolLiftOpen`, `SkiCarrierSystem.CopyOpenRunsAt`). Third, the staff on duty (`PatrolSweepRules.OnDuty`) and their ranks.
  Each patroller gets the vanilla clock-out (`TravelPurpose` Working removed: the shift-end write of `WorkerSystem.cs:245-248`, decompile 1.7.0f1) and one
  `TripNeeded` (Leisure, priority 128). The target is the road lodge or the Welcome Sign nearest the base of the lift, never the carrier
  itself. The bridge op `patrol read` counts the `Worker` rows kept (job, home and pay stay).
- **take**: a patroller creature walking within `InterceptRadiusM` of that target goes into the line of its lift (`TakePatroller`). It stays
  hidden until its `BoardAt` (the sweep start less its shortest ride). Then it boards ahead of the public line. One take per pass. A take
  that would stand in line only after `LastBoard` is refused.
- **sweep**: at a top, the carrier asks `PickTrail` (`PatrolSweepRules.HandOutTrail`). When no trail is left, `PlainDescent` goes toward a
  lift whose top has a trail left for nobody. Near the end of a trail, `NoteTrailEnd` marks it swept and answers the lap question (a lap
  must end by the closing plus `LapEndHours`). A swept trail reads as swept for the rest of the day.
- **watch**: a patroller not taken by its `LastBoard` is let go (its vanilla trip goes on). A taken patroller gets its `BoardEnd` at the
  take (from the later of its `BoardAt` and the end of its hidden walk). When it is still in line then, it leaves through the line pass.
  `ReleasePatroller` marks it, and the custody core releases it within its budget. A patroller off every vehicle is done.
- **roster**: first the staff on duty, then patrol staff called in from home (`PatrolSweepRules.CalledIn`). A called-in patroller gets the
  same one trip and has no `TravelPurpose` to remove. The roster hour is `PatrolSweepRules.RosterHour` (the walker roster, 13:00 for a 21:00
  closing). The pick (`PredictedLate`), the on-duty sends and the open slots keep the shift roster (`Area.ShiftRosterHour`). The `[armed]`
  line names it.
- **reach**: the call also comes early enough for the longest walk from the target of a planned lift to its loading point.
  `PatrolSweepRules.CallHourFor` plans this from `MaxWalkCallLeadHours` before the closing. The picks of each lift go at the call of that
  lift, read again then. Called-in staff are ranked by home distance (`HomeRank`). Vanilla's car reservation is queued for them before their
  trips (`AskCar`: `CitizenBehaviorSystem.GetCarReserveQueue`, the handshake of `WorkerSystem` and `SkiDaySystem`). The job of vanilla
  writes the `CarKeeper`. The watch samples each called trip (`SampleTrip`: home, walk, car, taxi, transit) and drops a trip that vanilla
  removed at home.
- **allowance**: the trip allowance of a called-in pick is the allowance of the city. `PatrolSweepRules.TripMemory` holds it: the
  door-to-arrival time of the ski-day guests from the trip day of `SkiDaySystem` (sampled every pass), and the called-in trips of the
  patrol. It is memory only and forgotten at a load. One area call serves the worst case. An on-duty pick leaves for its line at the
  on-duty call of its lift, or `ShiftEndMarginHours` before its own shift ends (`WorkerSystem.GetTimeToWork`, the vanilla end). The earlier
  time wins. It never goes home first.
- **replacement**: a pick is replaced once in four cases. A called-in pick is dropped at home. Or it is still at home `StuckHomeHours` after
  its call. Or it is clearly behind at its one check. Or the pick is no longer free at its send. The replacement is the next free staff
  member who can still reach the line (on duty first, then nearest home). The limit is the patrol jobs of the area per day (`Patrol
  [replace]` line). The chirp follows the final count (`SkiChirpRules.SweepFlag`), once per sweep.
- **standby**: each pick from home gets a standby from home (`StandbyCount`). A called-in arrival takes the lift at its target that still
  needs one (`TakeNeededLift`, `ChooseLift`) or stands down, also on its way (`AnyLiftNeeds`). At each send from home, an on-duty staff
  member who came in since the roster goes instead (`OnDutyInstead`, `Patrol [late roster]`). While an open slot of the area waits, that
  staff member fills the slot instead and the pick from home goes (`FillOpenSlot`). `[sweep]` counts the replacements that went.
- **caller plan**: each caller from home is planned with its own trip (`PatrolSweepRules.CallerTripHours`). The trip is the allowance of the
  day when vanilla's reservation would give it a car (`HasCarFor`). Otherwise it is the walk at 304 m per game hour along `WalkDetour` times
  the straight distance. It is ranked by that trip (`CallerRank`) and called that much earlier (from the roster at the earliest). It is not
  picked when even a send at the roster would stand in line after the ready time of the plan (`PredictedLate`). Such a slot stays open. Its
  first try at the shift roster takes on-duty staff only (`OpenSlotFirstTryOnDuty`). When nobody free on duty takes it, the call of its lift
  runs the full search (`PickReplacement`). That search takes on-duty staff, or a caller who can still make it. A trip planned on foot is
  no allowance sample.
- **car**: a caller is planned with a car only when the car that its trip would use (`CarFor`) is parked within
  `PatrolSweepRules.CarNearHomeM` of its home (`HasCarFor`). The vanilla trip starts at the lane of the parked car. The `[patroller]` line
  names where that car stood at the send.
- **closed hill**: the call plans no trail whose snow closed it (`SnowOpen`). A hill closed since the call
  (`SkiLiftChargeSystem.IsAreaClosed`) stops the sweep of the day (`HillClosed`). Patrollers in line are released, those on their way stand
  down, and no chirp comes. The summary counts every unswept trail that is not open now as closed since the call. The path of each caller is
  read at its departure (`ReadPath`). A caller planned with its car whose path does not drive is planned again on foot (`[mode]` line).
- **day**: the summary comes when nobody is out any more, or at the closing plus `HardEndHours` (the rest finish as plain riders). The
  Before phase (`ResetHour`, 04:00) resets the area. A midnight reset would drop a patroller in the middle of the descent. On a 21:00
  closing, a 2.82 h ride reaches the top after 23:00.
- **hub**: the summary counts every pick sent from home (standbys and stood-down ones too, because they all came in). It hands the count to
  the `PatrolSweep` event of the ledger (`Extra`). The sweep tooltip of the Today card leads with it, and 0 shows nothing. Memory only.

## Log discipline

"Patrol" lines are these. One `[armed]` comes per load. One `[plan]` comes per area and day at the roster. It names the picks by kind
(on duty, from home, standby, open slots) and the hours of the first and the last send. It is not held. One `[call]` comes per area
and day (or the reason there is none). One `[patroller]` comes per patroller and day (called at, home distance, car asked, left,
modes, at the target, walk, `ReadyAt`, `BoardEnd`, `LastBoard`, the end). One `[sweep]` summary comes per area and day. An
EXCEPTION line stops the system for the load. The `[call]` line waits for the last send of the day. The `[replace]`, `[late roster]`
and `[patroller]` lines of that day, written before it, are held and follow it (`AreaLog`). Held lines are never lost: the summary or the
reset writes them with a note. A `[replace]` line for a search that found nobody free on duty says so (`PatrolSweepRules.NoStandInText`).
