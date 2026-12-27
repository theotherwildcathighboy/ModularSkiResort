# TBarStationPadSystem: level ground at the T-bar's stations

A T-bar rider stands on the ground, so the last meters before the top wheel must be level. The station prefabs hold a pad for it
(`BuildingTerraformOverride`). The prefabs of both stations only cut (`m_DontRaise`). The mod lets the base's pad fill too, see The pad of the
base.
Engine citations are `File.cs:line` against the Game.dll decompile 1.7.0f1.

## How far the game draws a pad

The terrain draws a lot out to its smoothing width past the lot: `max(8, |size| / 12)`, 8 m for these lots. The offsets of the prefab
do not move this limit. A level part that reaches past it ends there with a hard edge, one terrain cell (3.5 m) wide. This is a reading of
heights in the game, because the terrain shader is not in the decompile. The heights read beside a base and a top
station fit it within 0.1 m (LiftBatch TB-34).

The soft edge of a base was read on a 1 m grid, on a hill of 30 %, with the station turned five ways. Cut ground goes from the level part to the
hill over 6.5 m, filled ground over 7 m (`TBarRules.BaseCutEdgeM`, `BaseFillEdgeM`). Both are straight. This fits the grid within 0.05 m on average.

- The top's cut window goes from local z -20 to 5.5 and 6.5 m to each side. On the line side the game draws it to -16, 8 m past the stub
  tip (`StationAlign.DrawnBackZ`). On an even slope the ground there lies under the station, so nothing is cut.
- The other three edges of this window lie 1 m around the mesh. The soft edge starts at the window, so a small window gives a low bank.
- The prefab of the base levels cut ground to local z -10.475 (`m_LevelMinOffset`), 2.475 m past its lot. No rope can follow the bank behind
  that from a slope of about 20 % on. So the system pulls the level part back to the lot, local z -8 (`StationAlign.LevelInLot`). The soft edge
  starts there.
- The chair and gondola bases also have a level part of 12 m past the lot. The lift tool still plans with all of it.

## The pad of the base

On the ground at its lot front, the downhill side, a base lies deep in the hill. On a hill of 24 % the bank in front of it is then 5.8 m high in 8 m.
The rope starts 3.4 m over the station and cannot follow it. This was the limit of the first version, about 20 %.

So the base stands higher (`StationAlign.LevelPlane`, `BuiltPlane`), on the ground at its wheel. The uphill half of the pad is cut, the
downhill half is built up. On a hill over about 22 % it stands higher still. There the ground 8 m past the stub tip is at most
`TBarRules.BaseBankM` (3.5 m) over it. It never stands over the ground at its stub tip.

Where the hill falls away behind the base, the built bank would be too steep for guests on foot. So the base stands lower there. The bank then
rises at most `TBarRules.MaxFillGrade` (0.8) on average over its 7 m, but the base never goes under the ground at its lot front. A lower base has a
higher bank on the line side. Where the rope cannot follow that bank, the spot is refused (`TBAR_BASE`).

| Even slope | Over the ground at the wheel | Built up at the lot front | Bank in front |
|---|---|---|---|
| 10 % | 0 m | 0.8 m | 1.6 m |
| 20 % | 0 m | 1.6 m | 3.2 m |
| 24 % | 0.3 m | 2.3 m | 3.5 m |
| 30 % | 1.1 m | 3.5 m | 3.7 m |

- `BuildingInitializeSystem` makes `BuildingTerraformData` at every start of the game (its query wants `Created`, :753-766), so the shipped prefab stays
  as it is. What a save holds: The pad in a save.
  The system takes `m_DontRaise` off in `OnGamePreload`, before the load draws the pads. If the prefab is not there yet, it does so after the load
  and draws the standing bases again. The log line of the load says so. The prefab comes from `SkiPrefabCatalogSystem`. The held prefab and
  the prefab of each new base are opened too, so no base is raised over a pad that only cuts.
- The fill window is `m_Smooth`, the lot.
- `BuildingUtils.CalculateLotInfo` fills nothing under a building with an `Elevation` over 0. A road-side building placed on land has none.
- Guests on foot come from below or from the side. The boot walk takes no grade over 0.8 (`BootWalkRules.MaxGrade`). LiftBatch TB-40 finds
  a way up the built bank on every slope to 31 %, from each door around it. It also covers hills up to 70 % behind the base.

## The pad in a save

- Vanilla writes the data of every prefab that the save uses, this pad too (`SerializerSystem`:103 with `BuildingTerraformData.Serialize`:25).
- The load makes separate entities from it. `ResolvePrefabsSystem` takes only the lock, the signature, the budget and the zone type from them and
  destroys them (:546). The prefab in memory keeps its own pad. So a save with an old pad gets the pad of the installed version.
- Without the mod the prefab is unknown. The entity from the save then stays as its stand-in (:532-545), with the pad of the save. The
  ground at a standing base stays the same. When the mod comes back, `PrefabSystem.Deserialize` (:899-909) finds the real prefab again.

## One ground for every plan

A line is planned before its stations stand, and again from the standing stations. Both plans must read the same ground, or the second one
refuses what the first one accepted. The terrain has one height per cell of 3.5 m and runs straight between the centers of the cells. So
`LiftLineInput.PadSampler` puts the pad to come on those cells. The lift tool, the build queue and the placement check of the base use it.

The game draws a new pad some frames after the station is built. `LiftLineInput.PadPending` compares the ground under a standing station with its
height. While the pad is not in the terrain, the line still plans with the pad to come. LiftBatch TB-42 plans each lift in all these states.

## The placement of the base

A base on too steep ground leaves a bank that no T-bar line can cross (`TBAR_BASE`). `StationFacingRefusalSystem` refuses such a
station while the player holds it, with the same sentence. It asks `LiftLineInput.TBarBaseRefusal`, which plans a test line of 120 m over the
ground there and reads the answer of `TBarLine`. So a base that may stand never gets this refusal from its line. The limit is
about 31 % on an even slope, also with 8 % across the line (LiftBatch TB-39).

`TBarLine` names a slope that is too steep or tilted before it looks at the station. So the check also measures the first 20 m of the track
(`TBarRules.BaseCutM`) against the same limits. The player reads `TBAR_GRADE` where the hill itself has more than 45 %, and `TBAR_TILT` where it tilts
more than 15 % to the side. A hill that is too steep only farther up does not refuse the base (TB-35).

A base that joins the end of a built line is not judged. An end counts when it lies under one of the station's stub
nodes or in the reach of the join (`StationAlign.JoinsEnd`). A move also gives the end that the station leaves a preview copy, at any distance.

## The height in the object tool

Vanilla stands a road-side building on the ground at its lot front (`ObjectToolSystem.CalculateHeight`, :1660-1705). For the base this is too
low (The pad of the base). The front of a top station is its uphill side. The approach then lies lower
than the station, and a cut does nothing there.

So `StationAlign.LevelPlane` sets the height of both. For the top: each meter of level ground in front of the wheel makes the bank behind it higher, so the level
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

- `CalculateHeight` adds `PlaceableObjectData.m_PlacementOffset.y`. While the tool holds a T-bar station, the system sets this offset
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
Ground that lies under an old top station was never cut, so it counts as it is. A sharp crest under the old pad is then cut off, so a station
near it can stand up to 2 m lower. The next move does not add to it.

The offset is the difference between this height and the drawn terrain at the lot front, because the tool itself reads the drawn terrain.

## The redraw

`TerrainSystem` draws a changed building's area from its lot bounds plus a small margin. The pad goes 8 m past the
lot. That part would keep the old ground until the next load. So the system calls `TerrainSystem.OnAreaChanged` (:5365)
for the whole pad, once for each T-bar station that is built, moved or deleted. It remembers the transform of each station, so an
update in place redraws nothing. After a load it only records the stations.

The 12 m runway of the other base stations has the same limit. The build queue plans with it (`LiftLineInput.PlacedPadReachM`).
