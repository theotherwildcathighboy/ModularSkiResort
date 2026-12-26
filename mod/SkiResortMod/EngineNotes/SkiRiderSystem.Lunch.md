# SkiRiderSystem.Lunch: the skier lunch break on top of the custody core

The pure rules are `SkiLunchRules.cs` (`LiftBatch` LU-1..LU-11). This partial applies them on top of the custody core (`SkiRiderSystem.cs`)
and the lift day (`SkiRiderSystem.Day.cs`).

## Steps

- **links**: `RefreshLunchLinks` pairs the lodges of the list of `SkiDayLunchShareSystem` with the stations of the known lifts
  (`SkiLunchRules.Links`), per ski area. It uses the top-level link of the lodge and the signs of the lift views. The links are rebuilt when
  the lift list or the lodge list changed, and every `LunchLinkRebuildFrames` (a sign moved). They are rebuilt sooner
  (`LunchLinkRetryFrames`, a few times) while a lodge or a station has no area yet. Main thread. Lodges x stations distance checks, never
  per frame.
- **decide**: `TryLunch` runs at two decision points. One is the top unload of a day rider with a lap ahead (`UnloadAtTop`). The other is
  the arrival of a day rider in the line of a base (the line pass, once per arrival). Four conditions must hold. The citizen is hungry, by
  the hash of the citizen or its party. It has not lunched today. A linked lodge has room for the members that come
  (`SkiLunchRules.PartySeats`, `PickLodgeBySeats` on the seats of the lunch job). The day guard (`MayLunch`) allows it.
  - "Hungry" is judged at the decision point nearest the hungry minute. `HungryAt` does this with `LeadMinutes` of the ride up or the run
    down to the next point, and `LunchGapFrames`. A big lift ride takes game hours, so "the first point after it" would start lunches late.
  - The board pass holds a ready taker in the line of a base until the line pass asked it (`HoldForLunchAsk`, `SkiLunchRules.HoldForAsk`).
    The board pass runs first and would board it before the ask, so base lodges would get no lunch.
- **seat**: `Hand` (one Set) puts the rider onto the lunch seat of the lodge. The seat is a `SkiSkierCarrierA` anchor marked
  `SkiCustodyVehicle` kind 7 (`KindDeckSeat`), with `m_Host` = the lodge. It is made on first use like the line anchors (`AnchorAt`). It is
  hidden. State `DeckSeat`, Host = the lodge. `m_LunchBodies` holds them. At `ArriveAt` the luncher sits visibly on a free seat of the own
  seat props of the lodge (`SkiRiderSystem.DeckSeats.cs`). A full deck, a lodge with no seats or a creature with no sitting clip stays
  hidden inside. `LunchEnd` hides it again (`EndLunch`).
- **walk**: a guest from the line of a base walks to the lodge in sight (`SkiRiderSystem.LunchWalk.cs`, rules `LunchWalkRules.cs`).
  `SeatLunch` asks `WalkToLunch` first. A top lunch has no such walk.
  - The walk is the walk home with the lunch lodge as its end: the same route, caps, camera distance and lanes. A refusal is the hidden
    walk, with the same times.
  - The guest leaves the rider table onto a walk carrier (`CarrierDay.Lunch`). `m_LunchWalks` holds its seat, and every lunch decision
    counts that seat (`LunchSeatsTaken`). The count per lodge is kept, not scanned.
  - The lunch keeps its end. A route longer than the straight walk makes the time at the table shorter, by the difference. No walk starts
    that leaves less than `MinJoinFrames`.
  - At the door, `LunchWalkDone` seats the guest (`SitAtLunch`). The lunch counts and its spend books at that point. It gives up when the
    lunch break is off, the lodge is gone, or the lunch or the day is over (`AtDoor`). Then the seat is free, the guest may lunch later
    that day, and `EndLunch` sends it on. Its end counts as an ended lunch.
  - A lift base that goes away does not stop the lunch. The guest is seated at once.
  - `WarmLunchRoutes` asks for one linked pair per line pass from 30 minutes before the first lunch. So the routes are ready.
- **present**: from `ArriveAt` (the end of the hidden walk), `CopyLunching` hands the citizen to the lunch job. The job
  (`SkiDayLunchShareSystem`, the only writer) lists it in the `LocationVisitor` buffer of the lodge once per stay. It removes the entry
  after the lunch. An ended lunch is handed over as "ended" for `LunchEndedFrames`. So the job removes the own entry of the mod, also after
  a load or with the switch off.
- **end**: `LunchPass` (in the line pass, with its own end budget) at `LunchEnd`: `SkiLunchRules.EndRoute`.
  - A top lodge: the ski-out point, then `TopHandoff` (a ski carrier) or the hidden lap.
  - A base lodge: the line of that base after the walk back. If its lift is gone or closed, the line of the nearest open lift.
  - Past the deadline, or the party going home: the way home.
  - Not a day rider: released at the walk lanes of the lift base.
  - A forced end (the seat or the lodge gone, an adoption, the watchdog) never skis off.
- **party**: one decision per party (the hash of its key). It is made only when every member that needs lunch can come, so a family lunches
  as one.
  - The memo holds `MemoFrames` and the seats of the members still to come (`Pending`). Members in the same base line go along in the same
    pass. Members that unload at the top or reach a linked station join with the same end (`JoinMemo`, `JoinGuard`).
  - A pending member may not come, because it was refused or the memo ran out. It leaves its party at that point (`LunchSplit`:
    `lunchSplits`). So the return gate of the lunchers never drops it as `regroupUnreachable`.
  - A pending member may no longer come, for a reason that is not lunch. Examples are going home, a top exit that is not a lap, or out of
    custody. It then leaves `Pending` in the next pass, with no split (`lunchPendingGone`). Its seat is free at once.
- **off**: the Options switch Lunch break (read every line pass), or an exception here. Every lunch ends in the next passes, no memo is
  kept, no new decision is made, and empty lunch seats retire (`SkiLunchRules.MayDecide` / `MustEnd` / `KeepMemo`).
- **events**: three events use the `DeckSeat` row of `SkiCustodyRules.Decide` (`LunchEvent`). They are the seat gone (`OnCarriersDeleted`),
  the lodge gone, and the watchdog (`Sweep`). `LunchHostCheck` finds a gone lodge every frame while a seat exists, so before the pass of the
  heal sees the seat.
- **guard**: every entry point from the custody core catches its own exception. A fault at one luncher puts out that guest alone
  (`LunchPutOut`, the rules of `SkiFaultBook`). `LunchFail` ends the lunch break for the load, and all custody stays on. It follows a fault
  with no guest, a second fault of the same guest, or the fifth fault of a game day. The bridge seam `DevLunchThrow`
  throws once at a named site.

## Memory and log

- A save made during a walk to lunch loads as a walk to the line the guest came from. The mark of the carrier names the lift base. The guest
  turns back to the line and is asked for lunch again there. Without a known route where it stands, it joins the line at once.
- Memory only: a load adopts a rider on a lunch seat with its lunch over (`AdoptLunch`). Empty seats are adopted too (no new seat per load).
- No log line inside a decision or an end (they run inside timed sections). The hourly `Riders [day]` line carries the lunch phrase. An
  exception logs one `!!!` line and turns the lunch break off for the load. A lodge removed with lunchers on its seat gives one `Riders
  [lunch]: N lunches ended: lodge gone` line after the timer of the frame (`FlushLunchLines`).
- Warm: the `WarmWalk` of the rider system (`SkiRiderSystem.cs`) pre-walks this code. The first lunch end of a game process pays the
  first-use compile of Mono.
