# TrailSystem.PipeEarth: the halfpipe's earthworks (engine half)

The pure solve is `PipeEarthworks` (EngineNotes/PipeEarthworks.md). This partial of `TrailSystem` plans the bed, runs the guards, pays
and writes. It holds the stand until the CPU heights follow.

## The door to the terrain

Gate TRAILTERRAIN keeps `HeightmapWriter` out of every `Trail*.cs` file. The bed goes through `PipeBedWriter.cs`, and only
`TrailSystem.PipeEarth.cs` may name that class. `PipeBedWriter` holds the pipe's own `HeightmapWriter` (read, write, verify).
It also reads the building lots from the static object search tree and the water depth for the guards.

## Mode

`PipeModeNow()` is `Earthworks` when `PipeBedWriter.TryMap` finds the base map (the cat track tool's gate). Else it is `Natural`.
In `Natural`, the pipe keeps the plain rules: the grade window and `PipeEvenM` (3 m).
Revalidate always judges a kept pipe `Natural`, on the ground it stands on. So a pipe whose bed changes later drops and refunds.

## Buy (`BuyPipeEarth`, from ApplyPark Place)

1. `PlanPipeEarth` reads the pre-image, solves the bed and rasters the bed and its skirt.
2. The cat track's guards run on the changed texels (`GradeGuards.Check`):
   - a building lot, stations included: `PipeBuilding`.
   - a lift line chord within 6 m: `LiftLine`.
   - water deeper than 0.1 m: `PipeWater`.
   - land outside the city: `PipeLand`. A trail that is itself partly outside the city (an old save) skips this guard.
3. `OtherTrailIn`: a changed texel on another trail refuses `PipeTrail`. This covers cat tracks, and bowls by their mask.
   It is the rule of every terrain write: another run keeps its ground and its band. Roads are not guarded.
4. Parity: the log line gives the largest gap between the CPU heights and the pre-image over the bed.
5. One `TryPay` takes `spec.Price + earth`. The write is verified. On a mismatch the pre-image goes back and the buy refuses `PipeGround`.
6. `SkiRunCatalogSystem.NoteTerrainChanged("halfpipe bed")` moves the terrain epoch. The trail views then read the new ground.
7. A pending bed (`BedWaits`) holds the stand of that trail in `ParkFeatureSystem`. It waits until the CPU heights at the five anchors
   are within 0.1 m of the plane, or for 600 frames. The stand then poses on the shaped bed, and the 60 s drift test sees no drift.

## Money and undo

`m_Paid` and the `Charged` value of the undo step hold `spec.Price` only. The earth cost is spent.
Removing the pipe, or undoing its placement, refunds the pipe and leaves the ground. The cat track tool does the same.

## Logs

- One `Trail [earth] BED SHAPED ...` line per buy, or the refusal with its guard and position.
- One `Trail [bed] ... caught up` or `TIMED OUT` line per bed.
- `TrailStrokeToolSystem.ParkLog.cs` logs a hover refusal once per trail, feature, rule and 5 m position.
