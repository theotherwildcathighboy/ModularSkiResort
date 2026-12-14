# TrailPropRules: the spacing, sides and clearances of snow guns, hydrants and light masts along a trail

A trail has a spine and a width, not a ring. So the prop walk runs along the two walls (spine +- half width) instead of around an
outline. `SkiRunPropSystem.Placer.cs` makes the entities with the same Diff and the same prop table as the area walk
(`RunPropPlacerRules.Props`, `Pick`). Tests: tests/TrailBatch (TB-P).

## Which props

Guns and hydrants stand when the trail has Snowmaking, masts when it has Lights (`TrailRules.FeaturesOf`). The flags, never the prop
count, decide snow and the bill.

## Spacing

The base spacing is the kind's default: guns 50 m on a piste and 60 m on a cat track, masts MastSpacingM (40 m). The spacing is that base
x 100 / the global density (the density slider, 25-200 %). It is clamped to MinSpacingM..MaxSpacingM. A converted trail carries its old
run area's spacing (`SkiTrail.PropGunM` / `PropLightM`). That spacing replaces the kind's default as the base. The density still scales
it.

## Sides

A trail narrower than BothSidesFromM stands its guns on its left wall (left and right of the spine's direction). A wider trail alternates
both walls slot by slot, with the guns starting left. Masts alternate both walls on every trail, starting right, as on a real night hill.
A mast every MastSpacingM on alternating sides throws overlapping pools across the run. Masts far apart on one wall light round pools
with dark snow between ("polka dots"). `TrailLightRules` has the light of one mast and the wash it gives.

## Clearances

Props stand EdgeOutsideM outside the wall. The ribbon feathers to the wall, so a base never sits on the snow band. Props keep EndClearM
off the spine's ends. They skip a slot inside another trail or a keep-out circle (lift stations). A gun moves off a mast by MastClearM.

## Facing

Masts aim into the trail and a little downhill (`MastAimRules`). Guns face along the edge, as on a run area.

## Terrain park pipes

On a lit terrain park with a halfpipe, the pipe's own mast pairs light that section (`TerrainParkRules.PipeMastPoints`). A wall mast
within ParkMastKeepM of a pipe mast is skipped. A gun moves off a pipe mast by MastClearM, as off a wall mast. So no two masts stand
closer than MinSpacingM.
