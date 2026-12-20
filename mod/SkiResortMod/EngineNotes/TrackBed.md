# TrackBed: the cat track grade's engine half

`TrackBed` holds the cat track grade's `HeightmapWriter` and reads what the solve and the guards need. It is not a Trail* file, and only
`TrailSystem.TrackEarth.cs` may name it (gate TRAILTERRAIN, EngineNotes/TrailSystem.TrackEarth.md). Main thread only.

## Obstacles (`Obstacles`)

The guards never let a grade reach lifts, lots or water.

- Lots: every `Building` / `Extension` lot (`BuildingData.m_LotSize` x 8 m, BuildingUtils.cs:72-86) in the static object search tree
  over the rect. Each lot also guards its cut / fill window from `BuildingTerraformData` (`GradeObstacles.LotWindow`,
  BuildingUtils.cs:571-617). GradeBatch GR-10b.
- Lift lines: every lift-line net edge (`SkiPrefabCatalogSystem.LiftLineTypes`), straight a -> d, `LiftClearanceM` (6 m) each side.
- Crossed runs: every run area of ours but cat tracks and shadowed areas, and every trail outline but cat tracks. Inside them the
  raster applies only the limited along-track correction (EngineNotes/CatTrackGrade.md).
- Water: the surface depth (`WaterUtils.SampleDepth`, WaterUtils.cs:80) above `WetDepthM` (0.1 m) on any texel the grade changes.
- Roads and other nets are not guarded. Their own `FlattenTerrain` overlay wins over the base map there.

## Solve inputs (`TryInput`)

The worker gets a `HeightSnapshot` of the rect plus the entered crossed runs (PlanGeometry.SnapshotRect) and the wet layer of the rect
(`FillWet`). A rect over `MaxSnapshotTexels` (4 M) has no snapshot: the tool solves inline on `TerrainUtils.SampleHeight`.
`GradeSnapshotProbe` counts reads outside the snapshot and the snapshot-vs-engine height difference.

## Plan (`PlanOn`) and write (`Write`)

1. Read the BASE rect (exact heights, no net or lot overlay). A failed read is TERRAIN_UNREAD.
2. Lay the earlier pieces' after-images over it (`Overlay`).
3. Re-raster on that ground (`GradeRaster.Build`) and check the guards (`CheckGuards`). Then check the along-track grade where a crossed
   outline reaches (`CrossingSteep`) and the crossed runs' bands before and after (`CrossedRunBand`).
4. `Write` writes the after-image and verifies it bit-exact by readback (`HeightmapWriter.Write`). A mismatch writes the pre-image back.

`NoteChanged` tells the run catalog to re-rate (the terrain epoch). The grade is free, like the vanilla terrain tool. The trail pays the
cat track fee.
