# SkiOperationsSystem: grooming sheds and pump houses at work

## Data flow

1. `ReadBuildings`: every `SkiGroomingShed` and `SkiPumpHouse` building that is placed (no Deleted, Temp, Destroyed or Owner). The count
   comes from the saved component of the same name. Absent = 1. The ski area is the nearest Welcome Sign within the ski area radius.
2. `ReadTrails`: the trails of `TrailSystem.Trails()` with the band and grade of the run catalog. A trail belongs to its bound sign.
   Trails and buildings without a sign form a group of their own. A trail that the player closed asks for no groomer
   (`OperationsRules.AsksForGroomer`). The machines still drive over it.
3. `Plan`: the network when a trail changed, the plan when a trail or a shed changed. Signatures decide, so a quiet city pays for the scan
   only.
4. `Feed`: `TrailSnowSystem` calls it before each pass. It sets the runtime limits of each `TrailSnowModel`: `FreeTopUp`, `GroomLimited`,
   `GroomFromM` / `GroomToM` (empty when it is not the trail's night) and `GunShare`. The defaults of the model limit nothing, so a
   failure or the grace leaves the resort as it was before 1.2.

The pumps are shared out at every pass. The queue reads the area each trail's guns wanted at the pass before (`WantAreaM2`). The air is
taken at half height between the lowest and the highest gun trail of the area.

After a load the first plan waits until every trail has its rating, one game hour at most. Until then no trail is groomed.

## The grace

`SkiOperationsGrace.m_LastFreeKey` on the city entity is the last open season without the buildings.

- New city: `OperationsRules.NeverFree`, written when the load ends.
- Save of 1.0.0 to 1.1.2: no component. The first simulation poll stores the season's key of that moment. The buildings are needed when
  the key is higher: at the start of the next open season, one month before the climate's winter.
- During the grace no plan is made, unless the hub or the colors ask.

The city entity has no PrefabRef. `LeftoverRecords.Query` (LeftoverClearSystem.cs) destroys entities with a saved type of ours and no
PrefabRef, so `Game.City.City` stands in its None list. Without it a load would destroy the city. Gate: SaveBatch SL-LR.

## Readers

| Reader | Calls |
| --- | --- |
| Snow model | `Feed` |
| `SkiGroomerSystem` | `GetsMachine`, `Revision` |
| Driving snowcats (`SkiGroomerSystem.Shed.cs`) | `Sheds`, `Rated`, `TryNightInput(gate, input, tours)` |
| `SkiCoverageOverlaySystem` | `Coverage(shed, door, selected)` every frame, `LookVersion`, `CoverageOff` |
| Hub (later) | `InForce`, `InGrace`, `TryGroom`, `TryPump`, `TryArea` |

The coverage colors use the new rules during the grace too: the player sees what the building will do.
