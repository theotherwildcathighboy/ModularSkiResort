# TBarStationPadSystem: level ground at the T-bar's stations

A T-bar rider stands on the ground, so the last 12 m before the top wheel must be level. The station prefabs hold a pad for it
(`BuildingTerraformOverride`): a cut to local z -20, 12 m past the lot's line side. The base cuts and never fills (`m_DontRaise`). The top cuts and fills.
Engine citations are `File.cs:line` against the Game.dll decompile 1.7.0f1.

## The height in the object tool

Vanilla stands a road-side building on the ground at its lot front (`ObjectToolSystem.CalculateHeight`, :1660-1705). The front of a base
station is its downhill side, so the whole pad is cut. The front of a top station is its uphill side. The approach then lies lower
than the station, and a cut does nothing there.

A pad that only cuts stands in a pit: on a slope of 22 % the top station was 6 m under the ground behind it. So the top station also fills.
`StationAlign.FillM` gives the height over the lowest ground of the pad: half of the pad's rise. The filled edge makes a ramp of 8 m.
This ramp stays under 42 % (`TBarRules.FillRampGrade`), so a steep hill gets less fill. The ramp lies outside the pad, on the
line side, so the slope of the ground there sets the limit. At 22 % the fill is 1.6 m and the station is 4.6 m deep.
The base station cannot do this. Its front stands at a road, and the game sets its height there.

- `CalculateHeight` adds `PlaceableObjectData.m_PlacementOffset.y`. While the tool holds the top station, the system sets this offset
  so that the station stands at `StationAlign.LevelPlane`.
- `ObjectToolSystem.InitializeRaycast` (:3328) also takes the offset out of the mouse ray. A new offset moves the point that the ray
  hits, so the offset goes half of the way per frame. It is exact when the rest is under 0.02 m.
- The offset is prefab data in memory. It gets its own value back when the tool drops the prefab, at a load and at an error.
- The station stands at most 6 m (`StationAlign.MaxSinkM`) under the highest ground of its pad. This covers an even slope up to about
  28 % and a level hilltop behind a slope of 40 %. On a steeper hill the ramp up to the pad is steeper than 55 %, and the lift tool
  refuses the line (`TBAR_TOP`).

`StationPlaceToolSystem.ResolveY` and `LiftLineToolSystem.EndRope` use the same plane, so a queued station and an open line end agree
with a station placed by hand.

## The redraw

`TerrainSystem` draws a changed building's area from its lot bounds plus a small margin. The pad goes 12 m past the lot, and its soft
edge 8 m more. That part would keep the old ground until the next load. So the system calls `TerrainSystem.OnAreaChanged` (:5365)
for the whole pad, once for each T-bar station that is built, moved or deleted. It remembers the transform of each station, so an
update in place redraws nothing. After a load it only records the stations.

The 12 m runway of the other base stations has the same limit. The build queue plans with it (`LiftLineInput.PlacedPadReachM`).
