# SkiMapSlideSystem: avalanches outside the ski areas

Engine citations are `Game.X/File.cs:line` or the class in the decompile 1.7.0f1. The rules are in `MapSlideRules.cs`.

## How the game's disasters decide what is hit

| Step | The game | A map slide |
|---|---|---|
| Target | `Building`, not `Placeholder`, not `Destroyed` (WeatherPhenomenonSystem) | the same, and never `Game.Objects.OutsideConnection` |
| Strength | the storm's intensity against the building's structural integrity (WeatherDamageSystem) | the load of its size, times its speed at that place, against the same integrity |
| Never destroyed | integrity of 100,000,000 or more | the same |
| City | `CityModifierType.DisasterDamageRate` | the same |
| Damage | added to `Damaged`. It stays until the building is rebuilt | the same event (`Game.Objects.Damage`) |
| Collapse | at 100 % the `Destroy` event and the destroyed icon | the same |

Integrity: `DestructibleObjectData`, or for zoned buildings 12,000 to 16,000 by level, or 15,000 for all others.

## The numbers

| Size | Load | Damage to a building of 15,000 in the middle of the path |
|---|---|---|
| 1 | 0 | none |
| 2 | 4,000 | 27 % |
| 3 | 12,500 | 83 % (a level 1 house of 12,000 collapses) |
| 4 | 20,000 | it collapses |
| 5 | 30,000 | it collapses, also well away from the center line, but only in the snow |

The load grows over the first 35 % of the path after the start zone and falls to nothing over the last 35 %. It falls with the square of
the distance from the center line and is 0 at the edge of the snow. Less than 3 % is no damage. These are design numbers, not measured ones.

One shape decides all of these: the drawn snow, the buildings that are hit or spared, and the people that are warned
(EngineNotes/SlideWidthRules.md).

One update hits 8 buildings at most, so a slide in a town is spread over its run. There is no limit per slide.

## When a slide starts

The danger is the one of a trail: new snow of the last 24 hours, warm hours, the start zone's steepness. It is counted once per 100 m of
height for all 288 hours of the climate year. `SlidesPerYear` (1.5) and `SmallPerYear` (3) are shared out by the danger of the hours. A
year with less than 4 hours of full danger has fewer slides. The option "Hazard frequency" scales both.

Each hour rolls once, for itself, so one storm can bring several slides. An hour brings one slide at most.

The dice comes from the hour and the map. The first hour after a load brings none, so a player cannot get a slide by loading again and
again.

## Several slides at once

| Part | With several |
|---|---|
| Rows | `MaxLying` (8) at most, counting those that are due, run and lie. With 8 an hour brings none |
| Ground | two slides never share ground. Where the snow of one lies, the hour takes another path (`PathTries`). The path is free again when the snow has melted, 2 to 72 hours after the slide by its size |
| Running together | a slide runs 2 to 10 s and a game hour lasts about 3 minutes. So two run together only when a slide with a warning starts as the next hour brings one |
| Question to the map | one at a time. The slide that asked gets the answer (`m_Asked`), the others ask after it |
| Warning | one `Duration` for all. It lasts from the first start to the last end, and goes away with the last slide that is due or runs |
| Buildings | a second slide adds to `Damaged`. A destroyed building is not hit again |
| Roads | a second slide on a road with debris keeps the wear from before the first one, and moves the cleanup to its own time |
| Cloud | `AvalancheCloudRules`: 4 clouds at once, one of them with the points of a large slide. A slide beyond that has no cloud |

## The warning

| Part | The game's | Used |
|---|---|---|
| Lead time | `CityModifierType.DisasterWarningTime`, 0 without an Early Disaster Warning System | yes |
| Siren | `EarlyDisasterWarningDuration` on that building | yes |
| Evacuation | `Endanger` event, then `InDanger` on the building | yes |
| Event journal, event icon | need an event prefab, and an event entity that a save keeps | no |

The game drops `InDanger` when its event has no `Duration` that still runs. So the city entity carries a `Duration` while a slide is due or
runs. It is a component of the game with plain numbers. A save without the mod loads it, and nothing reads it there.

The people stay away for 30 seconds after the start at the latest, and come back when no other slide is due or runs.

## After a collapse

- People inside are trapped. The game's rescue flow and death rate apply.
- A building that needs a road waits for a fire engine that clears the ruin (`CollapsedBuildingSystem`).
- A zoned building then disappears and the lot builds again. A placed building stays as a ruin with the game's own rebuild button.

## What the player is told

| Where | What | When |
|---|---|---|
| Today of the nearest ski area | "Avalanche above <district or street> destroyed 2 buildings" (ledger kind `MapSlide`) | it destroyed or damaged a building |
| Today of the nearest ski area | the line of road debris, and later that the road is clear | it left debris on a road |
| Chirper | `AvalancheBuildings`, with the district or street as its link | it destroyed or damaged a building |
| Chirper | `AvalancheStreet`, with the street as its link | road debris farther than `NewsReachM` (3 km) from every ski area |
| Chirper | `AvalancheRoad` or `AvalancheCutOff`, with the ski area as its link | road debris near a ski area, or on its only road |

A slide gets one chirp, the most serious one, and counts for the two slide chirps a day. A city without a ski area has no Today page and
gets the chirp alone. The place is the one of the first building destroyed, else of the first one damaged. The day ledger is kept in memory
only, so a load empties Today. A slide that a load interrupts counts the buildings after the load.

## What is spared

A path that touches a ski area carries no map slide. A ski area is its trails, its lift lines, the buildings of the mod and each building
merged into it. The test runs when a slide is chosen, when it starts, and after a load for a slide that runs. With the city's Natural
disasters off, a slide that is due or runs ends at once.

## Clock

Damage and debris follow the simulation clock (ResortBatch AV-C15). The look follows the pace of `SkiAvalancheCloudSystem`. In a city that
runs at a quarter of its speed the cloud is down first and the buildings fall some seconds later.

## Saved data

`SkiMapSlide`, a buffer on the city entity, only while a slide is due, runs or lies. A running slide keeps how far it has come. That
is written before each hit, so a load does not hit a building twice, also after an error. What it did to the city is the game's own data. Without the mod the buffer is an unknown type
and the game skips it.

## Cost

Option off: one test every 16 frames. Option on: a few comparisons. After a load or a
scan each update counts one height band of the year's danger, the longest single step. Each slide starts one worker job that finds what
stands in its path. `hazard mapslide` of the test bridge replies `maxMs`.
