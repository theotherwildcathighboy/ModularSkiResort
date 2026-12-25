# TBarStationPadSystem: level ground at the T-bar's stations

A T-bar rider stands on the ground, so the last 12 m before the top wheel must be level. The station prefabs hold a pad for it
(`BuildingTerraformOverride`): a cut to local z -20, 12 m past the lot's line side. Both stations cut and never fill (`m_DontRaise`).
Engine citations are `File.cs:line` against the Game.dll decompile 1.7.0f1.

## The height in the object tool

Vanilla stands a road-side building on the ground at its lot front (`ObjectToolSystem.CalculateHeight`, :1660-1705). The front of a base
station is its downhill side, so the whole pad is cut. The front of a top station is its uphill side. The approach then lies lower
than the station, and a cut does nothing there.

- `CalculateHeight` adds `PlaceableObjectData.m_PlacementOffset.y`. While the tool holds the top station, the system sets this offset
  so that the station stands at `StationAlign.LevelPlane`: the lowest ground of the pad.
- `ObjectToolSystem.InitializeRaycast` (:3328) also takes the offset out of the mouse ray. A new offset moves the point that the ray
  hits, so the offset goes half of the way per frame. It is exact when the rest is under 0.02 m.
- The offset is prefab data in memory. It gets its own value back when the tool drops the prefab, at a load and at an error.
- The station stands at most 6 m (`StationAlign.MaxSinkM`) under the highest ground of its pad. This covers an even slope up to about
  21 % and a level hilltop behind a slope of 45 %. On a steeper hill the ground before the station stays uneven, and the lift tool
  refuses the line (`TBAR_TOP`).

`StationPlaceToolSystem.ResolveY` and `LiftLineToolSystem.EndRope` use the same plane, so a queued station and an open line end agree
with a station placed by hand.

## The redraw

`TerrainSystem` draws a changed building's area from its lot bounds plus a small margin. The pad goes 12 m past the lot, and its soft
edge 8 m more. That part would keep the old ground until the next load. So the system calls `TerrainSystem.OnAreaChanged` (:5365)
for the whole pad, once for each T-bar station that is built, moved or deleted. It remembers the transform of each station, so an
update in place redraws nothing. After a load it only records the stations.

The 12 m runway of the other base stations has the same limit. The build queue plans with it (`LiftLineInput.PlacedPadReachM`).
