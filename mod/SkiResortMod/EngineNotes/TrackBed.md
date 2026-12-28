# TrackBed: the cat track grade's engine half

`TrackBed` holds the cat track grade's `HeightmapWriter` and reads what the solve and the guards need. It is not a Trail* file, and only
`TrailSystem.TrackEarth.cs` may name it (gate TRAILTERRAIN, EngineNotes/TrailSystem.TrackEarth.md). Main thread only.

## Obstacles (`Obstacles`)

The grade holds the ground of lots, and the guards never let it reach towers, the carriers' clearance or water.

- Lots: every `Building` / `Extension` lot (`BuildingData.m_LotSize` x 8 m, BuildingUtils.cs:72-86) in the static object search tree
  over the rect and `LotMarginM` (24 m) around it. `BuildingTerraformData` gives each lot its cut / fill window
  (`GradeObstacles.LotWindow`, BuildingUtils.cs:571-617). It also says whether the lot cuts, fills or both, and the plane height.
  A lot holds its ground (`GradeLots`, EngineNotes/CatTrackGrade.md). GradeBatch GR-10b, GR-32.
- Lift lines (`LiftEdge`): each rope lane of every lift-line net edge. Cuts pass. Fill must leave the carrier's lowest point
  `LiftTowerPlanConstants.FloorM` less `LiftTowerPlanner.LowSpanTolM` over the ground. Near a station the floor is lower
  (`ApproachFloor`). This is the rule of the hub's low-span warning. A span that is already too low refuses any fill under it.
- Lift towers: every lift node that is not a station. Any changed texel within the foot (`ChairFootM`, `GondolaFootM`, or the tram's
  footing) plus a texel's diagonal refuses.
- A halfpipe (TrailSystem.PipeEarth.cs) keeps the older rule: no change on a lot, or within 6 m of a line.
- Crossed runs: every run area of ours but cat tracks and shadowed areas, and every trail outline but cat tracks. Inside them the
  raster applies only the limited along-track correction (EngineNotes/CatTrackGrade.md).
- Water: the surface depth (`WaterUtils.SampleDepth`, WaterUtils.cs:80) above `WetDepthM` (0.1 m) on any texel the grade changes.
- Land outside the city (`CityLand`): any changed texel there refuses, the banks included. The preview gets the same check on the worker.
  Connect on an old cat track outside the city is refused by this too (EngineNotes/TrailSystem.TrackEarth.md).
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
   The base map has no building overlay. So on a lot and its 8 m apron the along-track and bank checks are left to the preview.
4. `Write` writes the after-image and verifies it bit-exact by readback (`HeightmapWriter.Write`). A mismatch writes the pre-image back.

With a `GradeHold` (the end stretch of a built track, EngineNotes/TrailSystem.TrackEarth.md) step 3 puts the held texels back to their ground
before the guards. `CatTracks` lists the outlines of the other cat tracks for it. `TakeBack` undoes such a write (`GroundPatch`).

`NoteChanged` tells the run catalog to re-rate (the terrain epoch). The grade is free, like the vanilla terrain tool. The trail pays the
cat track fee.

## A trail's regrade (`TryRegrade`, `PlanOf`)

`TryRegrade` reads the obstacles, the snapshot and the ground that must stay. That is the cat tracks, the trails with park features and the ways at
grade: roads, railways, paths, snow sheds and T-bar tracks. All are outlines. They come from the game's net search tree, not from a pass over every net of the city. A bridge and a tunnel leave the ground alone. `PlanOf` puts the solved change on the base map (EngineNotes/TrailRegrade.md).
