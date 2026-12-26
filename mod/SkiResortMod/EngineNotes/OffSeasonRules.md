# OffSeasonRules: why off-season halves staff and not upkeep

Decompile baseline `Game.dll` 1.6.0f1.

## Why staff and not upkeep

A city service building's monthly bill is (upkeep + the wage of every employee) x budget % (`CityServiceBudgetSystem.cs:392-421`).
The wage part comes from `CityServiceUpkeepSystem.GetUpkeepOfEmployeeWage` :628-643.

Lowering `WorkProvider.m_MaxWorkers` lays the surplus off in the game's own tick (`WorkProviderSystem.RefreshFreeWorkplace`
:199-230, `LayOffReason.TooMany`). So the wage part halves in the budget panel, the building's Upkeep section (:226-233) and the hub.

The upkeep part cannot be halved honestly, for two reasons:

- Our prefabs bill it through `ServiceConsumption.m_Upkeep`. `BuildingInitializeSystem` turns this into a `ServiceUpkeepData` with
  `m_ScaleWithUsage = false` (:1183-1191).
- The selected building's Upkeep section applies usage only to non-money resources (`UpkeepSection.cs:183-198` vs :206-211).
  A halved budget line would therefore show the full amount.

Upkeep stays full. Vanilla's Inactive (upkeep x0.1 and no wage: `CityServiceBudgetSystem.cs:396-411`) is the deep cut: the resort uses it
for the closed months, the player whenever he likes.

## Two clocks

| Clock | True when | Effect |
| --- | --- | --- |
| Season (`Step` with `StaysInSeason`) | 12 hours without an open run, but not while the season it opened in still runs | Half staff, and the buildings close |
| Waiting (`Step` alone) | 12 hours without an open run | Half staff only |

Both go back one hour after a run opens. So a thaw in January halves the staff and closes nothing. A trail that opens and closes with
the weather moves nothing: every open hour starts the 12 hours again.

After a load the season clock takes the saved state. The waiting clock cannot know how long the runs were closed: it starts at the load,
except when the saved staff reads half (`ReadsHalf`, `WaitingAtLoad`). So a load neither lays off nor hires.

## Which building rests when

`ServiceActionOf` decides for the buildings that serve only skiing. Lodges and the school keep `CloseActionOf`.

| Building | Closes | Opens |
| --- | --- | --- |
| Lodge, Ski School | The area turns off-season | The area is back in season |
| Bus depot | Never (`SkiDepotRules.StaysOpen`): its buses run the city's lines all year | At once, when the resort closed it in an older save |
| Grooming shed | Off-season, outside the guns' season and the open season | There is snow to groom, or the area is back in season |
| Pump house | Off-season, outside the guns' season | Its guns want water, or the area is back in season |
| Ski Patrol | Off-season, outside the guns' season and the open season, also in an area whose tram runs in summer: it has no work there | `PatrolWork`, or the area is back in season |

- The pump house must open before the trails do: without its water no trail would reach its bar.
- The patrol must be there for the season's first avalanche control at 05:00. Coverage reads one thing: the building is not Inactive
  (`SkiResortAttractivenessSystem.CopyActivePatrols`). Staff and efficiency do not count. So an opened patrol covers within seconds.
- `PatrolWork` has three signals, and none of them needs a patrol. So a closed patrol cannot keep itself closed (ResortBatch PC-1, PC-2).
  - The area's danger word is Moderate or higher, in any month. The danger is computed for closed trails too. Control starts at
    Considerable, hours later (PC-3, every fixture climate).
  - A trail is open now. The area itself waits one hour more.
  - In the work season a trail has snow enough for a groomer.
- A patrol close waits while the danger lasts (`PatrolCloseDue`). A storm in the rest months opens the patrol for the time of the danger.
  Which patrols wait is not saved. After a load such a patrol stays open until the next season is over.
- After a load, the close of an open patrol also waits until the first hazard pass has given the danger (`AwaitsDanger`, at most 32 polls).
- Trails open on snow alone. The score and the season never read a closure for avalanche danger (gate HZ-SEASON).
- A close happens on the edge only (`RestDue`). So a building that the player switched on in summer stays on, and one that the player
  switched off is never opened: it has no `CloseMarker`.
- After a load the edge is unknown. The buildings close only when no building of the area carries the marker (a save from before the
  rule). Otherwise the open ones are the player's. One case stays open. When the player
  switches on the only closed building of an area, no marker is left there. That building closes once more after a load.
- A shed built off-season stays on until the next close.
