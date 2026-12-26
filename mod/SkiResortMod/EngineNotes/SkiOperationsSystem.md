# SkiOperationsSystem: grooming sheds and pump houses at work

## Data flow

1. `ReadBuildings`: every `SkiGroomingShed` and `SkiPumpHouse` building that is placed (no Deleted, Temp or Owner). The count
   comes from the saved component of the same name. Absent = 1. The ski area is the nearest Welcome Sign within the ski area radius.
   A destroyed building only keeps its hub row. A switched-off one (`IsOn`: `BuildingOption.Inactive`, as every building of the mod)
   does nothing: the plan and the pumps read the buildings that are on. `ShedsOff` / `PumpHousesOff` count the others for the hub. A
   building without power counts as off too. Neither prefab takes power now, so the test runs only when the entity has an
   `ElectricityConsumer`.
2. `ReadTrails`: the trails of `TrailSystem.Trails()` with the band and grade of the run catalog. A trail belongs to its bound sign.
   Trails and buildings without a sign form a group of their own. A trail that the player closed asks for no groomer
   (`OperationsRules.AsksForGroomer`). The machines still drive over it.
3. `Plan`: the network when a trail changed, the plan when a trail or a shed changed. Signatures decide, so a quiet city pays for the scan
   only.
4. `Feed`: `TrailSnowSystem` calls it before each pass. It sets the runtime limits of each `TrailSnowModel`: `FreeTopUp`, `GroomLimited`,
   `GroomFromM` / `GroomToM` (empty when it is not the trail's night) and `GunShare`. It also sets what the bill reads: `GroomShare` and
   `BilledAtBuildings`. The defaults of the model limit nothing, so a
   failure or the grace leaves the resort as it was before 1.2.

The pumps are shared out at every pass. The queue reads the area each trail's guns wanted at the pass before (`WantAreaM2`). The air is
taken at half height between the lowest and the highest gun trail of the area.

## The snowmaking order

`SkiSnowOrder.m_Rank` on a trail is its place in the player's order. The first move in an area writes the order the player saw on every
trail with snow guns there. A trail without a rank comes after the ranked ones, in the default order. A trail under its opening bar gets
snow before every other one, whatever the player ordered. A reshaped or split trail keeps its place (`TrailSystem` snapshot). `Waiting`
numbers the trails that want snow and got no water: the hub shows the place in the line.

After a load the first plan waits until every trail has its rating, one game hour at most. Until then no trail is groomed.

## The grace

`SkiSetting.OperationsLastFreeKey` on the city entity is the last open season without the buildings.

- New city: `OperationsRules.NeverFree`, written when the load ends.
- Save of a release before 1.2: no value. The first simulation poll stores the season's key of that moment. The buildings are needed when
  the key is higher.
- The stored value is one number for the city: the latest key of all ski areas and of the climate (`SeasonWindowRules.Key`), by the map's
  own dates (`AutomaticKeyOf`). A player can change the months while the loaded city is still paused, before the first poll. With the player's
  months the stored key could then be one too high, and the next winter free. Each area
  needs the buildings from the day its own season with a higher key opens (`InForceFor`, `OperationsRules.InForceFor`). The latest day is
  the one on which the climate's next season opens. The other areas keep their free season meanwhile. After the climate's opening no change of
  the months gives the free season back. The hub's notice names the month (`SeasonWindowRules.FreeUntilMonth`).
- During the grace no plan is made, unless the hub or the colors ask.

The city entity has no PrefabRef. `LeftoverRecords.Query` (LeftoverClearSystem.cs) destroys entities with a saved type of ours and no
PrefabRef, so `Game.City.City` stands in its None list. Without it a load would destroy the city. Gate: SaveBatch SL-LR.

## Money

All prices are start values in `OperationsPrices.cs`, except the price and the upkeep of the buildings themselves, which stand on the
prefabs (`SkiCatalog.Operations`).

- The game bills the upkeep of the buildings. This system bills the bought units, per elapsed frame (`AccrualMeter`). Both are part of the
  hub's Buildings cost (`UnitUpkeepOf`), so each shows up there once.
- The trails keep `PerHaShare` of the charge per hectare for grooming and snowmaking once the buildings are needed. Grooming follows the
  part a groomer really gets to, snowmaking the area the guns really make snow on. Lights and the grooming of a cat track stay whole: a cat
  track is groomed without a shed.
- During the free season the trails pay as in 1.1. A bought unit pays its upkeep then too.
- Selling pays `SellPercent` of the price. Bulldozing a building pays nothing back for its bought units.

- A building that the resort closed for the off-season (`Unit.Resting`, `OffSeasonStaffSystem.IsClosedByResort`) bills a tenth, as
  any building that is off. Vanilla bills the building, this system its bought units (`OperationsPrices.OffShare`). The hub counts it
  apart from one that the player switched off: its row reads Closed, and no trail blames it.

## Guests

Missed grooming costs guests once the buildings are needed (`GroomDemandRules`). `GroomDemandOf` gives the ski area's factor:

| The trail's plan | Factor |
| --- | --- |
| Every night | 1.00 |
| Every 2nd night | 0.95 |
| Every 4th night | 0.85 |
| Never | 0.75 |

- A trail that the groomers reach only in part (`GroomShare`) lies between its plan's factor and 0.75.
- The area's factor is the mean of its open trails, weighted by their value for the attraction (`RunPart.Value`). A closed trail and one
  without enough snow have no value there, so they do not count. A trail that never asks for a groomer counts with 1.00.
- The factor is 1 during the free season, before the trails have their ratings, and while the resort itself rests the sheds.
- `SkiDaySystem` takes it once per area and hands it to `SkiDayRules.Chance`. That is the only place where it enters: after the caps, for
  residents and tourists alike. The attraction score does not know it.
- The hub shows the loss and the trails it comes from in the Buildings view, also for a ski area without a shed.

## The notice of the free season

`GraceNotice` is on from the load until the player closes it (`SkiSetting.NoticesClosed` on the city, saved) or the buildings are needed. The
month it names is the opening month of the ski area the hub shows (`SeasonWindowRules.FreeUntilMonth`).

## Readers

| Reader | Calls |
| --- | --- |
| Snow model | `Feed` |
| `SkiGroomerSystem` | `GetsMachine`, `Revision` |
| Driving snowcats (`SkiGroomerSystem.Shed.cs`) | `Sheds`, `Rated`, `TryNightInput(gate, input, tours)` |
| `SkiCoverageOverlaySystem` | `Coverage(shed, door, selected)` every frame, `LookVersion`, `CoverageOff` |
| Hub (`SkiResortHubUISystem.Operations.cs`) | `InForceFor`, `GraceNotice`, `TryArea`, `SnowOrder`, `Units`, `TryGunless` (the open groomed trails without snow guns and their price), `TryPumpFeed`, and the player's `ChangeUnits`, `MoveSnow`, `CloseGraceNotice`, `GroomDemandOf` |
| `SkiResortStatsSystem` | `GroomWhyOf`, `PumpSupplyOf` (why a trail is not groomed, why its guns stand still), `Units`, `UnitUpkeepOf` |
| Trail tool (`TrailStrokeToolSystem.Guns.cs`) | `HasPumpHouse`, `RereadUnits`, `TryPumpFeed` |
| `OffSeasonStaffSystem` | `AppendUnits`, `HasWork` (is there snow to groom, do the guns want water) |
| `SkiDaySystem` | `GroomDemandOf` |

The coverage colors use the new rules during the grace too: the player sees what the building will do.
