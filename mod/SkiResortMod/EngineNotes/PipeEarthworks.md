# PipeEarthworks: the halfpipe's bed and skirt (pure half)

`PipeEarthworks.cs` is pure (Unity.Mathematics only). `tests/TrailBatch` links it (TB-PE1..PE7). The engine half that reads and writes
the heightmap is `TrailSystem.PipeEarth.cs` (EngineNotes/TrailSystem.PipeEarth.md).

## The bed

- Footprint: the pipe's 120 m along the trail by the pipe's width, grown by `BedMarginM` (3 m) on every side.
- Pitch: a least-squares fit of the ground along the axis over a `SampleM` (2 m) grid. The fit is clamped into the pipe's grade window
  (`TerrainParkRules.PipeGradeMinPct`..`PipeGradeMaxPct`, 18-45 %). Real superpipes are shaped to one steady pitch.
- Level across the axis: one plane, `Height(p) = H0 - Grade * dot(p - Origin, Axis)`.
- Height `H0`: the mean of the samples plus `Grade * mean(t)`. Then cut equals fill over the bed samples.
- `MaxCutM`, `MaxFillM` and `DepthM` are the deepest cut and fill of the samples. A `DepthM` above `EarthMaxM` (10 m) refuses as `PipeDeep`.

## The skirt

A texel outside the bed is at distance `d` from the nearest bed edge `e`. It takes `ground + depth(e) * SkirtWeight(d, w)`.
The skirt width is `w = min(SkirtMaxM, SkirtMinM + |depth| * SkirtRun)`: 4 m, plus 3 m for each meter of depth, at most 34 m.
`SkirtWeight` is `1 - smoothstep(0, w, d)`. The depth is the bed plane minus the bilinear pre-image at `e`.
So the skirt meets the bed with no step and fades into the ground with no cliff. TB-PE3 bounds its slope.
A change under `ChangeEpsM` (1 cm) is not written.

## Raster, cost, anchors

- `Rect` clips the bed and the widest skirt to the map. `Raster` fills `Before`, `After`, `Zone` (0 untouched, 1 skirt, 2 bed), `CutM3` and `FillM3`.
- `Cost` is (cut + fill) x `EarthPerM3` (1 per m3), rounded to 10. The cat track's fee is per hectare. The pipe pays per m3, because
  its depth varies far more than its area.
- `Anchors` gives five points along the axis. `TrailSystem.BedWaits` compares the CPU heights with the plane there.
