# AvalancheZoneRules: the avalanche paths of a whole map

The scan answers three questions for the whole terrain: where can a slide start, how far can it run, and how large can it get. It reads
the terrain and the water only. Snow, forest and weather change the danger of a day, not the path.

## The grid

The game keeps 4096 x 4096 heights over 14,336 m (3.5 m apart). The scan takes the middle one of every 4 x 4 heights. That gives
1024 x 1024 cells of 14 m.

## Start cells

A cell is a start cell when the terrain factor of the danger rule (`AvalancheRules.Terrain`, natural ground) is 0.40 or more. At full snow
load the danger is that factor. No slide runs under a danger of 0.40 (`HazardSlideRules.SlideFrom`). So a gentler slope can never slide at
the default hazard frequency. The limit is a grade of 57 %, about 30 degrees. A start also needs 8 start cells among the 25 around it.
A cut bank beside a road is no slope.

## Paths

- The start cells are sorted by height. The highest free one is the next release.
- The path comes from `SlidePathRules.WalkInto` and `EndOf`, the code of a trail's slide. The ground is the 14 m grid.
- The path ends where water is deeper than 0.5 m.
- The size is the largest one that the length and the drop allow (`AvalancheSizeRules.MaxSize`).
- The start cells within two half widths of the path are then taken. So paths lie side by side, and they join in the gullies.
- A path that carries size 1 only is dropped. Such a slide hurts nothing.

The kept points hold the line within a tenth of the half width. A path has 6 points on average.

## Numbers (whole maps, .NET on one thread, a fast desktop, 2026-12-23)

| Map | Start cells | Paths of size 2 / 3 / 4 / 5 | Time |
|---|---|---|---|
| Corwen, a town below one ridge | 43,396 | 159 / 287 / 252 / 196 | 45 ms |
| Old Tappan, mountains on all sides | 353,603 | 672 / 849 / 697 / 1,508 | 194 ms |

`MaxZones` is 8,192. A lower cap is wrong, not only incomplete. The scan goes from the top down, so a full list loses the lowest slopes,
and those are next to the town. With 2,048 Old Tappan lost 1,678 paths.

What the view draws: EngineNotes/AvalancheAreaRules.md. Tests: TrailBatch AV-M1 to AV-M8, on a 7 km square of each map.
