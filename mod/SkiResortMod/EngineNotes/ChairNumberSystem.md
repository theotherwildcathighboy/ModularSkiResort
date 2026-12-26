# ChairNumberSystem: the numbers on chairs and cabins

Every chair and every gondola cabin has a number, 1 to N per lift. The mod draws it on plates near the camera. The rules are in
`ChairNumberRules.cs`. Engine citations refer to the 1.7.0f1 decompile.

## Why plates and not tiles

The towers have number tiles: Secondary child entities (`TowerNumberTileSystem`). That is right for an object that stands still.
A chair moves:

- A child of a moving object needs `Relative` and `InterpolatedTransform`. The engine visits every such child each frame
  (`RelativeCullingJob`, PreCullingSystem.cs:1307-1384), near or far.
- An owner that is Updated loses its Secondary children (`SecondaryObjectSystem` query, SecondaryObjectSystem.cs:4237-4247). Each edit of a line
  makes its chairs Updated.
- Tiles are saved. 3,000 carriers would put 12,000 to 27,000 objects into each save.

So the numbers are a pool of 64 GameObjects, made at run time like the trail ribbons. Nothing is saved. There is nothing to clean up in a city.

## The number

- `ChairPinSystem.WheelBuilds` counts the builds of the loop cache. The system numbers again at each build, never per frame.
- The numbers follow the places on the rope. The chair ahead has the lower number.
- Number 1 stays with its chair. After a hold, all places shift by the same amount, so the order stays. When that chair is gone, the chair with
  the lowest number becomes 1.
- A bulldozed span opens the rope, and the loop is gone until the span is drawn again. The system keeps the numbers of all living carriers in
  between (`ChairNumberRules.Memory`). It forgets a carrier only when its entity is gone.
- The numbers follow the mover's places. The mover keeps the order when all chairs come from the last build at the same rope length
  (`LiftMoverMath.PlanSlots`: Carry, EvenInOrder). It also keeps it when each chair stands on its own section (Seed). Otherwise it uses
  its grid by entity index. The grid can change the order. Then number 1 stays with its chair and the others are counted again in the new order.
- After a load no chair has a number yet. The mover lays the chairs on an even grid by entity index, and number 1 is the lowest index.
- Each loop is numbered alone. Two lifts side by side never share a count.

## The frame

1. PreCulling. Vanilla's `CameraUpdateSystem` runs first in this phase (SystemOrder.cs:670), so the camera is that of this frame. Photo Mode and
   the cinematic camera drive the same camera. The code reads its position, its field of view and its height in pixels.
2. The box of each loop is tested against the show distance. No loop near: no job.
3. `PickJob` reads the `Transform` of the near loops' carriers after the mover job. It keeps the nearest 64 in the picture.
   It drops a carrier that is dead, Deleted or Hidden. The bulldozer and Move It hide the original under their preview.
4. CompleteRendering. `CompleteRenderingSystem` has completed the engine's upload before it runs this phase (CompleteRenderingSystem.cs:43-53).
   That upload depends on the same Transforms. So `ChairNumberPlaceSystem` waits for nothing new. It moves the plates to the poses.

Chairs have no TransformFrame buffer, so the engine draws them at `Transform` exactly (EngineNotes/ChairPinSystem.md). Plate and chair agree.

## The distance

A plate shows while its digits are at least 2 pixels tall. This gives 56 m at 1080p and 111 m at 2160p with a 45 degree view. A long lens shows
it from farther, up to 400 m. At 2 pixels a plate is a few pixels wide, so its arrival is hard to see. The view cone keeps chairs beside the camera from taking the pool.

## The look

- The import negates the model file's x. The plate table is in the game's frame, so its x is the file's x negated. Field test 2026-12-25: with
  the file's x the number stood on the other side of the backrest, beside the painted 27.
- One opaque HDRP/Lit material, as the trail ribbons have. So sun, night, lamps, fog and shadows act on it as on other objects.
- The renderer has the lighting inputs of vanilla's batches (`SetupSnowRenderer`). Without the ambient probe a plate is too dark at night.
- Vanilla's snow cover does not reach it. A plate stays clean in snowfall.
- Border, field and digits lie side by side in one plane, 4 mm in front of the metal. Nothing overlaps, so nothing flickers.
- A dark rim closes the 4 mm. The plate has the size and place of the plate painted on the model, so that one never shows from the side.
- A plate on a new carrier has the motion of the camera alone for one frame. Without this it smears across the picture.
- The colors are those of the plate on the models. Beyond the distance the model's own plate shows. Its LOD2 body has no plate.
- At most 8 plates are built in one frame, the nearest first. The digits' picture is made with the first numbered lift, at the load.

## Tests

LiftBatch CN-1 to CN-8 hold the rules. MoverBench B-9 measures the pick with 3,000 carriers in the picture.
