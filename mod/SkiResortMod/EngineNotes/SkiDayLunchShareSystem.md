# SkiDayLunchShareSystem: the lunch share of the lodges

## Why a share

- A lodge has a real capacity, its lunch seats (`ResortParkRulesSystem`: `VisitLocationData` = `LodgeDef.Seats`).
- In the simulation, a claimed skier sits in the lodge all day (`CurrentBuilding` = the lodge, an entry in its `LocationVisitor` buffer:
  `CitizenTravelPurposeSystem` `ArriveJob.SetPresentVisitor`, 1.7.0f1). Most of them are really on the hill.
- Each pass, this system keeps a stable share of the claimed skiers in the buffer of a lodge (`SkiCatalog.LunchSeatRatio`, about 28 %). It
  removes the rest. Stable means `SkiDayRules.LunchKeep`, a hash of the citizen entity: the same skiers stay listed pass after pass.
- A removed skier is never added back (vanilla adds only on arrival). Town visitors are never touched.
- Vanilla occupancy is then (town visitors + lunch skiers) / seats. The lodge panel reads like a real lodge. Town seekers avoid a lodge that
  is busy at lunch (capacity penalty, 2x hard cap, `CitizenPathfindSetup.cs:408-419`). Our skiers do not crowd the venue value of their own
  lodge (`LeisureSystem.cs:754-763`).

## Safety (1.7.0f1)

- The stay is matched by `Leisure` target == `CurrentBuilding` (`LeisureSystem.cs:419-424`), not by the buffer. So a removed skier still
  runs its stay.
- When it leaves, `LocationVisitorSystem.ProcessVisitorLeftJob` finds no entry and only disables `CurrentVisit`
  (`LocationVisitorSystem.cs:41-55`, no history entry). `LocationVisitorMismatchSystem` is `[DebugWatchOnly]`.
- `ParkVisitorCounter` was bumped on arrival.
- The buffer is saved. A save holds fewer entries of a vanilla type (no new data). After a load the claims are gone (memory only). Skiers
  present at the save count as town visitors until they leave.

## Job and hand-over

- Own system and own job handle (not the chain of `SkiDaySystem`). So vanilla readers of `LocationVisitor` never wait on the claim chain.
- `SkiDaySystem` hands over the claimed citizens and its lodge list after each completed pass (`Refresh`, main thread). The job writes only
  the buffers of our lodge entities.

## Lodge seats for the hub

The same job reads, per lodge, the vanilla numbers for the "Lodge seats" fold of the hub. There are three numbers. The first is the capacity
(`LeisureUtils.TryGetProviderCapacity`, the call behind the Park visitors row of the info panel). The second is the people inside. This is
the buffer length after the trim, because our lodges carry no ride queue, so it equals `LeisureUtils.CountPresent`. The third is the park
visitor counter (`ParkVisitorCounter`, saved by the game). `Fold` keeps them per lodge with the fullest moment of the ledger day
(`SeatRules`, memory only). These are read-only lookups in the existing job: no new hook, no sync point, nothing saved.

The count of the job is the buffer at its pass. So the fold can lag the info panel by the arrivals and departures of vanilla since then.
While paused, `FreshenWhilePaused` reads each lodge with the own call of the panel (`LeisureUtils.GetProviderVisitors`) and the skiers as
the job counts them. It never raises the fullest moment (only a job pass does). `DevRead` (bridge op `lodgeSeats`) gives the age of the
numbers. These are the frames since they were read, and since the fold of the hub last copied them.

## The lunch break

This job is the ONLY writer of the `LocationVisitor` buffers of our lodges (gate LUNCHWRITE in `tools/check-custody.js`). It has two more
inputs from `SkiRiderSystem.CopyLunching`:

- the lunching map (citizen to lodge and stay): the custody skiers on a hidden lunch seat of a lodge after their walk in
- the ended map (citizen to lodge): lunches that just ended, or were adopted from a save. Lodge Null is the custody sweep: every custody
  rider off a lunch seat.

One rule per entry, `LunchBufferRule.Classify` (pure, `ResortBatch` LB-1..LB-8):

- A lunch skier here is kept (on only).
- The own entry of the mod is removed in both modes, and counted as Ended. It is an entry added this load, or one handed over as ended or
  adopted. It is also the entry of a custody rider with no `CurrentBuilding` (a lunch that ended in the last job interval before a save).
  This is `LunchBufferRule.Ours`.
- A foreign entry goes only by the own rule of vanilla, and only while on. It goes when its citizen is gone, or when it is inside another
  building (Stale). An entry with no `CurrentBuilding` stays (the load cleanup of vanilla keeps it too).
- A claimed skier is kept while its lunch clock says "at lunch" (`SkiLunchRules.ClockAtLunch`, the custody draw) when on. When off, the flat
  share keeps it. A town visitor is kept. With the lunch break off, every foreign entry gets exactly the flat-share rule (LB-3, LB-8).

Then come the adds (on only). Each lunch skier of the lodge that is not listed is added once per stay, with the `ParkVisitorCounter` bump of
vanilla. The add-backs (`LunchBufferRule.AddsBack`) run when on, and once in the first off pass after an on pass. A claimed skier inside
that its rule keeps is listed again while the lodge has a free seat (no bump). Off all along, nothing is added. A mod-made entry is removed
by the mod, because vanilla removes only entries of the `CurrentBuilding` of the citizen (`docs/PIPELINE.md`).

The sweep lodges stay in the job. These are a lodge that left the hand-over with a lunch entry still listed. They are also every lodge with
a lunch seat (adopted from a save too). The job runs for them even before a hand-over, or without one. So the lunch entries of a save go at
the first pass after the load. Nothing is saved.

## Log lines

ARMED once per load (with the mode). A mode line when the lunch break is switched. `SkiDays [lunch] first pass` once per load. `SkiDays
[lunch] day N` per game day with Diagnostics on.
