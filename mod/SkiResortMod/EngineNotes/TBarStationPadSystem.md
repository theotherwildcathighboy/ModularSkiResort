# TBarStationPadSystem: level ground at the T-bar's stations

A T-bar rider stands on the ground, so the last meters before the top wheel must be level. The station prefabs hold a pad for it
(`BuildingTerraformOverride`). The base cuts and never fills (`m_DontRaise`).
Engine citations are `File.cs:line` against the Game.dll decompile 1.7.0f1.

## How far the game draws a pad

The terrain draws a lot out to its smoothing width past the lot: `max(8, |size| / 12)`, 8 m for these lots. The offsets of the prefab
do not move this limit. A level part that reaches past it ends there with a hard edge, one terrain cell (3.5 m) wide. This is a reading of
heights in the game, because the terrain shader is not in the decompile. The heights read beside a base and a top
station fit it within 0.1 m (LiftBatch TB-34).

- The top's level part goes to local z -20 in the prefab. The game draws it to -16, 8 m past the stub tip (`StationAlign.DrawnBackZ`).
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

So the top station stands on the lowest ground of its drawn pad (`StationAlign.LevelPlane`). At 22 % it is 5.3 m under the ground behind it.
A higher station would need a step at the pad's edge, because no ramp is drawn there. The rope would then pass too low over that step.
The first tower stands 12 m from the station or farther. The highest tower holds the rope at 4.8 m.

- `CalculateHeight` adds `PlaceableObjectData.m_PlacementOffset.y`. While the tool holds the top station, the system sets this offset
  so that the station stands at `StationAlign.LevelPlane`.
- `ObjectToolSystem.InitializeRaycast` (:3328) also takes the offset out of the mouse ray. A new offset moves the point that the ray
  hits, so the offset goes half of the way per frame. It is exact when the rest is under 0.02 m.
- The offset is prefab data in memory. It gets its own value back when the tool drops the prefab, at a load and at an error.
- The station stands at most 6 m (`StationAlign.MaxSinkM`) under the highest ground of its pad. The rope clears the pad's
  edge on a slope up to about 24 %, also with a level hilltop behind it. On a steeper hill the lift tool refuses the line (`TBAR_TOP`).

`StationPlaceToolSystem.ResolveY` and `LiftLineToolSystem.EndRope` use the same plane, so a queued station and an open line end agree
with a station placed by hand.

## A station that is being moved

The terrain keeps the station's old pad until the move is done. The terrain's building query excludes `Temp` and `Deleted`
(`TerrainSystem.cs:2895`), and the tool calls `OnBuildingMoved` only after the apply (`ObjectToolSystem.cs:3671`). So a new place that
overlaps the old one reads the old cut.

`StationAlign.BareGround` gives the hill without that pad: a straight line along the old axis, between the ground just outside both ends of
the old pad. The pad system uses it for the height of both stations, the refusal uses it for the bank. A sharp crest under the old pad
is cut off, so a station near it can stand up to 2 m lower. The next move does not add to it.

The offset is the difference between this height and the drawn terrain at the lot front, because the tool itself reads the drawn terrain.

## The redraw

`TerrainSystem` draws a changed building's area from its lot bounds plus a small margin. The pad goes 8 m past the
lot. That part would keep the old ground until the next load. So the system calls `TerrainSystem.OnAreaChanged` (:5365)
for the whole pad, once for each T-bar station that is built, moved or deleted. It remembers the transform of each station, so an
update in place redraws nothing. After a load it only records the stations.

The 12 m runway of the other base stations has the same limit. The build queue plans with it (`LiftLineInput.PlacedPadReachM`).
