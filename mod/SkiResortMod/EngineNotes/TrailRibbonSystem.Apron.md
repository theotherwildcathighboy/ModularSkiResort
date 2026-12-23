# TrailRibbonSystem.Apron: the base aprons and their build stages

The base aprons follow `BaseApronRules`. An unjoined trail end near a lift station runs out to the station as a flat groomed ribbon. So
the base reads as one groomed area around the lift instead of round tongues that stop short of it. A natural trail gets none: it shows
the game's snow down to the station. A station with no runout that a groomed trail connects to (the riders' reach,
`StationGroundRules.Links`) gets one patch from that trail. A patch is not laid where its way is steeper than `PatchMaxGrade`.
See TrailRibbonSystem.md for the ribbon itself.

## The mesh

Each trail end gets one mesh, laid by `TrailRibbonRules.Lay` with the trail's own end look (groomed), its shown share and its melt. The
drape is the ribbon's (`ScheduleDrape`). Nothing is saved and nothing is charged: the runout follows the trail, the station and the
obstacles at every check.

## Stages

The work runs only on a frame that the trails' own build left idle, one stage per frame:

1. Gather: a Burst job reads the obstacles around the runout: buildings and extensions by their lot, at-grade roads, trees and water.
   It also reads the terrain under the runout (the signature). The job is registered as a reader of the static and net search trees, the water and the terrain.
2. Key: the runout's inputs and obstacles are compared against the apron's last build. The same key skips the build.
3. Lay: `TrailRibbonRules.Lay` runs on a worker thread, then the drape jobs run, then the mesh is attached at once (a few thousand
   triangles).

## Order of checks

A runout whose inputs changed (its trail was rebuilt, or a station moved) is checked first. Otherwise one apron per `ApronStepS` is checked
in turn, which catches a road or a lodge built next to it.

## Logs

An [apron] line is written when the number of runouts changes (at most once per `TerrainLogS`), with the slowest stage.
