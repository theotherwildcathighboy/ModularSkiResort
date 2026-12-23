# SkiOperationsSystem: grooming sheds and pump houses at work

## Data flow

1. `ReadBuildings`: every `SkiGroomingShed` and `SkiPumpHouse` building that is placed (no Deleted, Temp or Owner). The count
   comes from the saved component of the same name. Absent = 1. The ski area is the nearest Welcome Sign within the ski area radius.
   A destroyed building only keeps its hub row. A switched-off one (`IsOn`: `BuildingOption.Inactive`, as every building of the mod)
   does nothing: the plan and the pumps read the buildings that are on, `ShedsOff` / `PumpHousesOff` count the others for the hub. A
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

`SkiOperationsGrace.m_LastFreeKey` on the city entity is the last open season without the buildings.

- New city: `OperationsRules.NeverFree`, written when the load ends.
- Save of 1.0.0 to 1.1.2: no component. The first simulation poll stores the season's key of that moment. The buildings are needed when
  the key is higher: at the start of the next open season, one month before the climate's winter.
- During the grace no plan is made, unless the hub or the colors ask.

The city entity has no PrefabRef. `LeftoverRecords.Query` (LeftoverClearSystem.cs) destroys entities with a saved type of ours and no
PrefabRef, so `Game.City.City` stands in its None list. Without it a load would destroy the city. Gate: SaveBatch SL-LR.

## Money

All prices are start values in `OperationsPrices.cs`, except the price and the upkeep of the buildings themselves, which stand on the
prefabs (`SkiCatalog.Operations`).

- The game bills the upkeep of the buildings. This system bills the bought units, per elapsed frame (`AccrualMeter`). Both are part of the
  hub's Buildings cost (`UnitUpkeepOf`), so neither shows up in no line and neither shows up twice.
- The trails keep `PerHaShare` of the charge per hectare for grooming and snowmaking once the buildings are needed. Grooming follows the
  part a groomer really gets to, snowmaking the area the guns really make snow on. Lights and the grooming of a cat track stay whole: a cat
  track is groomed without a shed.
- During the free season the trails pay as in 1.1. A bought unit pays its upkeep then too.
- Selling pays `SellPercent` of the price. Bulldozing a building pays nothing back for its bought units.

## The notice of the free season

`GraceNotice` is on from the load until the player closes it (`SkiNoticesClosed` on the city, saved) or the buildings are needed. The
month it names is `SnowGunPlumeRules.OpenSeasonStartMonth` of the climate's winter.

## Readers

| Reader | Calls |
| --- | --- |
| Snow model | `Feed` |
| `SkiGroomerSystem` | `GetsMachine`, `Revision` |
| Driving snowcats (`SkiGroomerSystem.Shed.cs`) | `Sheds`, `Rated`, `TryNightInput(gate, input, tours)` |
| `SkiCoverageOverlaySystem` | `Coverage(shed, door, selected)` every frame, `LookVersion`, `CoverageOff` |
| Hub (`SkiResortHubUISystem.Operations.cs`) | `InForce`, `GraceNotice`, `SeasonStartMonth`, `OpenSeason`, `GunSeason`, `TryArea`, `SnowOrder`, `Units`; the player's `ChangeUnits`, `MoveSnow`, `CloseGraceNotice` |
| `SkiResortStatsSystem` | `GroomWhyOf`, `PumpSupplyOf` (why a trail is not groomed, why its guns stand still), `Units`, `UnitUpkeepOf` |

The coverage colors use the new rules during the grace too: the player sees what the building will do.
