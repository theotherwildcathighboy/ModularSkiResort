# SkierRibbonRules: how a skier's gear follows the drawn trail ribbon

`SkierRibbonRules` decides where a skier's skis or board stand on a trail. They stand on the drawn trail ribbon (`TrailRibbonRules`), not
on the bare terrain under it. On the terrain the gear sat 0.07-0.24 m under the ribbon. The file is pure (Unity.Mathematics plus
`TrailRibbonRules`) and Burst-callable. `SkiCarrierSystem`'s `MoveJob` adds the lift to the terrain height.

## One lift function with the ribbon

The lift is the ribbon's own: `TrailRibbonRules.LiftAt`, the one per-vertex function that `Lay` lays every grid vertex with. It covers
the walls and their noise insets, round or joined ends, and the fray of a free end. It also covers the thin-snow patches, a closed piste's
dissolve, and a joined end's sink or rise. A ribbon change therefore moves both the ribbon and the skier.

The frame (`RibbonFrame`: length, joined ends, caps, shown share) is the trail's. `TrailRibbonRules.FrameOf` builds it from the same
inputs that the ribbon system lays with.

## Off the spine

Off the spine (the glide in from the unload point, and the lead-out), `GlideLift` reads the surface at the skier's own point. The
stations' keep-clear is included.

## Not modeled on the spine

On the spine the skier stands at the value of `LiftAt`. These parts of the drawn surface are not modeled there:

- the keep-clear points (guns, masts, stations)
- a slide's bed
- the drape's sag raise over convex bumps (`RibbonSagJob`, up to `SagMaxM`)
- the per-row snow depth (the skier reads its own spine sample)

## Matching the mesh

`MeshLift` blends `LiftAt` at the four grid vertices around the skier, as the mesh draws it. The rows lie every `RowStepM` along the laid
length, and the columns follow the widest width. The smooth function alone would float the skis up to 0.06 m over the drawn chords of
the feathers.

## Joined ends

At a joined end the skier stands on the higher of the two ribbons (`VisibleJoin`). A yielding end sinks under its neighbor, and the
neighbor's own surface is what the eye sees there.

## Natural trails

A natural trail draws no surface of its own (`RibbonSlice.Bare`). Its skiers stand on the terrain (`BareLift` is 0). Where its end lies
inside a joined neighbor's drawn area, they stand on the neighbor's ribbon (`VisibleJoin`). With the chop and ice marks (a developer
switch), the skis sink at most `EdgeLiftM` plus the overlap bias (about 0.06 m) into a patch. Host gate: TB-NS6.

## Tests

TrailBatch SR-1..SR-5 lay real ribbons with `TrailRibbonRules.Lay` and gate this file against them.
