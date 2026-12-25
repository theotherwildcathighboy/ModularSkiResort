# TBarStationPadSystem: level ground at the T-bar's stations

A T-bar rider stands on the ground, so the last meters before the top wheel must be level. The station prefabs hold a pad for it
(`BuildingTerraformOverride`). Both stations cut and never fill (`m_DontRaise`).
Engine citations are `File.cs:line` against the Game.dll decompile 1.7.0f1.

## How far the game draws a pad

The terrain draws a lot out to its smoothing width past the lot: `max(8, |size| / 12)`, 8 m for these lots. The offsets of the prefab
do not move this limit. A level part that reaches past it ends there with a hard edge, one terrain cell (3.5 m) wide. This is a reading of
heights in the game, because the terrain shader is not in the decompile. The heights read beside a base and a top
station fit it within 0.1 m (LiftBatch TB-34).

- The top's cut window goes from local z -20 to 5.5 and 6.5 m to each side. On the line side the game draws it to -16, 8 m past the stub
  tip (`StationAlign.DrawnBackZ`). On an even slope the ground there lies under the station, so nothing is cut.
- The other three edges of this window lie 1 m around the mesh. The soft edge starts at the window, so a small window gives a low bank.
- The base's level part ends at its lot, local z -8. The next 8 m are the soft edge, a bank that the rope can follow. With a level part to
  -20, a slope of 11 % gave a bank 2.4 m high in one cell. No tower could hold the rope over it.
- The chair and gondola bases also have a level part of 12 m past the lot. The lift tool still plans with all of it.

## The placement of the base

A base on too steep ground leaves a bank that no T-bar line can cross (`TBAR_BASE`). `StationFacingRefusalSystem` refuses such a
station while the player holds it, with the same sentence. It asks `LiftLineInput.TBarBaseFits`, which plans a test line of 120 m over the
ground there and reads the answer of `TBarLine`. So a base that may stand never gets this refusal from its line. The limit is about 21 % on
an even slope. A base that joins the end of a built line is not judged. An end counts when it lies under one of the station's stub
nodes or in the reach of the join (`StationAlign.JoinsEnd`). A move also gives the end that the station leaves a preview copy, at any distance.

## The height in the object tool

Vanilla stands a road-side building on the ground at its lot front (`ObjectToolSystem.CalculateHeight`, :1660-1705). The front of a base
station is its downhill side, so the whole pad is cut. The front of a top station is its uphill side. The approach then lies lower
than the station, and a cut does nothing there.

So `StationAlign.LevelPlane` sets the height. Each meter of level ground in front of the wheel makes the bank behind it higher, so the level
part is short. It goes 7 m before the wheel on a gentle hill and 4.5 m on a steep one. On the steepest hills, and on a hill that tilts across
the line, it is 3 m. The riders step off about 9 m before the wheel and let go of the bar at 4.5 m at the latest.

The rope limits the height. It leaves the station 3.4 m over the plane, and the highest tower holds it at 4.8 m, 12 m from the station or
farther. Between them it must stay over the riders (`RopeSpare`, the floor of the planner). A short level part is better for the rope too,
because the edge of the hill then lies near the wheel.

| Even slope | Level part | Bank, mean | Bank, steepest | Height of the bank |
|---|---|---|---|---|
| 10 % | 6.5 m | 25 % | 35 % | 2.0 m |
| 15 % | 5.3 m | 35 % | 50 % | 2.8 m |
| 22 % | 4.6 m | 50 % | 72 % | 4.0 m |

The bank is 8 m wide. The steepest part is its upper end (LiftBatch TB-28 prints the mean).

A level hilltop behind a slope is different. The rope would touch the edge of the hilltop, so the station goes down until the rope clears.

## One height per place

The rope clears at two heights of the station: a high one and one about 2 m deeper. Between them it never does, because the cut then has not
reached the riders' feet but the rope is already lower. An earlier rule took the first height that cleared. On a hill of 20 % with a tilt of 5 %
a few centimeters decided, so the station jumped 2 m between places 1 m apart. LiftBatch TB-38 holds that hill.

- On an even or tilted slope the high place is right everywhere. A rope up to 0.05 m too low keeps it.
- Over the edge of a hilltop the station goes down over the next 0.05 m of rope, not in one step. On a sharp edge this is less than 1 m of
  drag. There the lift tool refuses the line on up to 2 m of the way.
- The planner accepts a rope up to 0.10 m too low on the last 12 m before the top (`LiftTowerPlanner.FloorTol`), because no tower may stand there.
- The rule wants 0.15 m of spare rope where the hill allows it. A line keeps its towers when its station moves away, so its rope hangs lower.
- The rule has no memory. Nothing depends on the way that the station came.

- `CalculateHeight` adds `PlaceableObjectData.m_PlacementOffset.y`. While the tool holds the top station, the system sets this offset
  so that the station stands at `StationAlign.LevelPlane`.
- `ObjectToolSystem.InitializeRaycast` (:3328) also takes the offset out of the mouse ray. A new offset moves the point that the ray
  hits, so the offset goes half of the way per frame. It is exact when the rest is under 0.02 m.
- The offset is prefab data in memory. It gets its own value back when the tool drops the prefab, at a load and at an error.
- The station stands at most 6 m (`StationAlign.MaxSinkM`) under the highest ground of its pad. The rope clears an even slope up to about
  38 %, and a level hilltop behind a slope up to about 24 %. On a steeper hill the lift tool refuses the line (`TBAR_TOP`).
- The planner gives the last tower place, 12 m from the station, its own sample, and the place where the riders step off too. So the answer
  does not change with the length of the line.

`StationPlaceToolSystem.ResolveY` and `LiftLineToolSystem.EndRope` use the same plane, so a queued station and an open line end agree
with a station placed by hand.

## A station that is being moved

The terrain keeps the station's old pad until the move is done. The terrain's building query excludes `Temp` and `Deleted`
(`TerrainSystem.cs:2895`), and the tool calls `OnBuildingMoved` only after the apply (`ObjectToolSystem.cs:3671`). So a new place that
overlaps the old one reads the old cut.

The game keeps the ground without any building in its base height map (`TerrainSystem.heightmap`). `TBarBareHill` reads the part under the old
pad once when a station is picked up, about 20 x 20 texels. `StationAlign.BareGround` uses it over the old pad, and the drawn terrain elsewhere.
So a moved station gets the height of a new one at the same place. The pad system uses this hill for the height of both stations, the refusal
uses it for the bank.

If the map cannot be read, `BareGround` takes a straight line along the old axis, between the ground just outside both ends of the old pad.
Ground that lies under the old station was never cut, so it counts as it is. A sharp crest under the old pad is then cut off, so a station
near it can stand up to 2 m lower. The next move does not add to it.

The offset is the difference between this height and the drawn terrain at the lot front, because the tool itself reads the drawn terrain.

## The redraw

`TerrainSystem` draws a changed building's area from its lot bounds plus a small margin. The pad goes 8 m past the
lot. That part would keep the old ground until the next load. So the system calls `TerrainSystem.OnAreaChanged` (:5365)
for the whole pad, once for each T-bar station that is built, moved or deleted. It remembers the transform of each station, so an
update in place redraws nothing. After a load it only records the stations.

The 12 m runway of the other base stations has the same limit. The build queue plans with it (`LiftLineInput.PlacedPadReachM`).
