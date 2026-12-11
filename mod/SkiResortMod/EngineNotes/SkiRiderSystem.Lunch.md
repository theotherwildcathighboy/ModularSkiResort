# SkiRiderSystem.Lunch: the skier lunch break on top of the custody core

The pure rules are `SkiLunchRules.cs` (`LiftBatch` LU-1..LU-11). This partial applies them on top of the custody core
(`SkiRiderSystem.cs`) and the lift day (`SkiRiderSystem.Day.cs`).

## Steps

- **links**: `RefreshLunchLinks` pairs the lodges of the list of `SkiDayLunchShareSystem` with the stations of the known lifts
  (`SkiLunchRules.Links`), per ski area (the top-level link of the lodge, the signs of the lift views). The links are rebuilt when the lift
  list or the lodge list changed, and every `LunchLinkRebuildFrames` (a sign moved). They are rebuilt sooner (`LunchLinkRetryFrames`, a few
  times) while a lodge or a station has no area yet. Main thread. Lodges x stations distance checks, never per frame.
- **decide**: `TryLunch` runs at two decision points: the top unload of a day rider with a lap ahead (`UnloadAtTop`), and the arrival of a
  day rider in the line of a base (the line pass, once per arrival). Conditions: hungry by the hash of the citizen or its party, not
  lunched today, a linked lodge with room for the members that come (`SkiLunchRules.PartySeats`, `PickLodgeBySeats` on the seats of the
  lunch job), and the day guard (`MayLunch`).
  - "Hungry" is judged at the decision point nearest the hungry minute (`HungryAt` with `LeadMinutes` of the ride up or the run down to the
    next point, `LunchGapFrames`). A big lift ride takes game hours, so "the first point after it" would start lunches late.
  - The board pass holds a ready taker in the line of a base until the line pass asked it (`HoldForLunchAsk`,
    `SkiLunchRules.HoldForAsk`). The board pass runs first and would board it before the ask, so base lodges would get no lunch.
- **seat**: `Hand` (one Set) puts the rider onto the lunch seat of the lodge: a `SkiSkierCarrierA` anchor marked `SkiCustodyVehicle` kind 7
  (`KindDeckSeat`), `m_Host` = the lodge. It is made on first use like the line anchors (`AnchorAt`). It is hidden. State `DeckSeat`, Host =
  the lodge. `m_LunchBodies` holds them. At `ArriveAt` the luncher sits visibly on a free seat of the own seat props of the lodge
  (`SkiRiderSystem.DeckSeats.cs`). A full deck, a lodge with no seats or a creature with no sitting clip stays hidden inside. `LunchEnd`
  hides it again (`EndLunch`).
- **present**: from `ArriveAt` (the end of the hidden walk), `CopyLunching` hands the citizen to the lunch job. The job lists it in the
  `LocationVisitor` buffer of the lodge once per stay and removes the entry after the lunch (`SkiDayLunchShareSystem`, the only writer).
  An ended lunch is handed over as "ended" for `LunchEndedFrames`, so the job removes the own entry of the mod (also after a load or with
  the switch off).
- **end**: `LunchPass` (in the line pass, with its own end budget) at `LunchEnd`: `SkiLunchRules.EndRoute`.
  - A top lodge: the ski-out point, then `TopHandoff` (a ski carrier) or the hidden lap.
  - A base lodge: the line of that base after the walk back. If its lift is gone or closed, the line of the nearest open lift.
  - Past the deadline, or the party going home: the way home.
  - Not a day rider: released at the walk lanes of the lift base.
  - A forced end (the seat or the lodge gone, an adoption, the watchdog) never skis off.
- **party**: one decision per party (the hash of its key), only when every member that needs lunch can come, so a family lunches as one.
  - The memo holds `MemoFrames` and the seats of the members still to come (`Pending`). Members in the same base line go along in the same
    pass. Members that unload at the top or reach a linked station join with the same end (`JoinMemo`, `JoinGuard`).
  - A pending member that does not come (refused, or the memo ran out) leaves its party at that point (`LunchSplit`: `lunchSplits`), so the
    return gate of the lunchers never drops it as `regroupUnreachable`.
  - A pending member that can no longer come for a reason that is not lunch (going home, its top exit is not a lap, out of custody) leaves
    `Pending` in the next pass, with no split (`lunchPendingGone`). Its seat is free at once.
- **off**: the Options switch Lunch break (read every line pass) or an exception here: every lunch ends in the next passes, no memo, no new
  decision, empty lunch seats retire (`SkiLunchRules.MayDecide` / `MustEnd` / `KeepMemo`).
- **events**: the seat deleted (`OnCarriersDeleted`), the lodge removed (`LunchHostCheck` every frame while a seat exists, so before the pass
  of the heal sees the seat), and the watchdog (`Sweep`): the `DeckSeat` row of `SkiCustodyRules.Decide` (`LunchEvent`).
- **guard**: every entry point from the custody core catches its own exception (`LunchFail`: the lunch break off for the load, all custody
  stays on). A rider whose fallback release throws too is left to the heal (`SkiCustodyHeal.NoteLunchOff`). The bridge seam
  `DevLunchThrow` throws once at a named site.

## Memory and log

- Memory only: a load adopts a rider on a lunch seat with its lunch over (`AdoptLunch`). Empty seats are adopted too (no new seat per load).
- No log line inside a decision or an end (they run inside timed sections). The hourly `Riders [day]` line carries the lunch phrase.
  An exception logs one `!!!` line and turns the lunch break off for the load. A lodge removed with lunchers on its seat gives one
  `Riders [lunch]: N lunches ended: lodge gone` line after the timer of the frame (`FlushLunchLines`).
- Warm: the `WarmWalk` of the rider system (`SkiRiderSystem.cs`) pre-walks this code, because the first lunch end of a game process pays
  the first-use compile of Mono.
