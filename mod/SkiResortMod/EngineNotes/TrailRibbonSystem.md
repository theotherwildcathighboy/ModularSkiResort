# TrailRibbonSystem: the trail ribbon mesh, its jobs, stages and rebuild triggers

Header: `Systems/TrailRibbonSystem.cs` (slides: `Systems/TrailRibbonSystem.Slide.cs`).

## What it draws
Each trail gets one runtime mesh with its snow, corduroy and ice (a natural trail does not: see Natural trails). A GameObject with a
MeshRenderer draws it. Nothing here is an entity. So nothing can reach a save. A load rebuilds every ribbon. The option "Snow on
trails" (ShowTrailRibbons) hides them all.

## Layout and terrain
- Layout and textures are `TrailRibbonRules` (pure, tests/TrailBatch TB-R*).
- A Burst job (`RibbonHeightJob`) samples the terrain under the plan. It reads `TerrainHeightData` height and normal per vertex. It is a
  registered CPU height reader (`TerrainSystem.AddCPUHeightReader`), the same contract as the snow injection.
- The layout clips its cells at a smooth outline field. It adds a skirt under every outline segment. So the vertex count is the grid plus
  two per outline point (`RibbonPlan.Xz.Length`, not Rows x Cols).
- The lift is straight up. The shading normal is the world normal.
- `SampleHeight` gives its normal in heightmap space (1.7.0f1 `TerrainUtils.cs:139-157`, raw height steps per texel).
  `TerrainHeightData.scale` converts it (`TrailRibbonRules.WorldNormal`). Unconverted, it tilts about 56 times too far at the default scale.
  A lift along it goes mostly sideways. That gives V-notches and slivers at the edge, and triangles turned over on rough slopes.
  The ribbon then lights like a wall.
- Two more Burst jobs on the same reader raise each top triangle over the bulges between its corners. `RibbonSagJob` works per triangle
  and `RibbonRaiseJob` scatters. The limits are `SagClearanceM` and `SagMaxM`. The status line names the count.
- Tangents and bounds of every mesh come from `MeshFrameJob` (a worker), never from `Mesh.Recalculate*`.

## Natural trails
A natural trail shows the game's own snow. Its ribbon draws nothing (`TrailRibbonRules.DrawsNothing`). Its entry keeps its keys and its
shown share, so the trail's name on the hill still fades with its snow. It has no mesh and no terrain signature. A slide on it draws the
bed and the relief as on any trail.
- A trail that ends on a natural trail gets a free end (round, frayed), not a join (`EndOf`). There is no ribbon to join.
- A natural trail gets no base apron. A trail end joined only to a natural trail can get one.

## Slides
The snow on a hit bridge deck is a separate object per edge (`TrailRibbonSystem.Deck.cs`, DeckSnowRules.md).

`AvalancheLookRules.cs` holds the look. The fourth surface is the slide's scoured bed. The crown step (curb) and the debris (pile, two LOD
meshes) are separate objects per slide trail. They are built behind the ribbon's stage 4 in their own stages (5 curb, 6 pile, 7 pile LOD 1).
A Burst job drapes them as CPU height readers too. The pile only moves (rise, sink, LOD swap). It needs no rebuild.

A bowl never has a ribbon (`TrailRibbonRules.NoRibbon`). It has a record like a natural trail, so the same poll finds its slide. A build
for it skips the ribbon's layout and mesh. Stage 3 reads the signature heights and hands over to the relief stages. The curb's bed grid
then draws the whole bed, because no ribbon draws a part of it (`SlideLook.Over` is empty).
- Its wedge uses the natural snow material.
- Its vertices stand on `PileGround` with a chord of `BedCellM`. On the plain drape, 0.2 % of the bed of a 693 m slide lay under the ground.
  It showed as white flecks. Vertices that end in the ground (a lift under 0) stay on the plain terrain.
- The bed grid ends in a hem (`BedHemM`) that goes into the ground, so its edge never floats. The part of a trail's slide outside the
  trail has the hem too.
- A slide that came into the bowl from another trail is drawn whole by that trail.
- TrailBatch AV-BS1..BS4.

## Surfaces
Four shared opaque materials: groomed corduroy, packed, icy, and the slide's bed. They use HDRP/Lit through `Shader.Find`. The material
library's "Default" template is the fallback. Base color and normal map use UV0 only. A detail map on UV1 never rendered. A stripped
`_DETAIL_MAP` variant is the likely cause. So the corduroy is the base map itself. The chosen shader and keywords are logged once.

## A base being built (r124)
r120 check, October: a closed trail whose guns build its base drew a full sheet. Its made snow was deeper than `PatchyFullM`, so the
cover was 1. On the grass it read as a lake: one flat color, a stencil outline, and two round islands past the built part. The islands
are stretches of the same trail that the lowest guns reached, amid bare segments. The material is the plain ribbon material
(smoothness 0.25 to 0.3, no emissive). The blue is the sky light of that hour on a slightly blue albedo. Vanilla's snow shows the same
blue in the winter shots. Now such a trail moves to `TrailRibbonRules.BuildShow` (0.6). Its snow fades toward the outline over
`ThinFringeM` (`ThinFringe`), and a property block grays it (`ThinTint`, with the melt's `WetTint`). An open trail keeps its full sheet.
TrailBatch TB-L9.

## The snow look in every light (r144)
r140 check: groomed trails read tan at dusk and in storm light, dark gray-brown at night next to glowing vanilla snow. The ribbon got
no ambient light: `LightProbeUsage.Off` hands a MeshRenderer no ambient probe, while vanilla batches carry
`RenderSettings.ambientProbe` (BatchDataSystem.cs:2673, 1.7.0f1). Lit by the warm low sun alone, white snow turned tan. Now every
runtime snow renderer goes through `SetupSnowRenderer` (TrailRibbonSystem.Render.cs): BlendProbes and every rendering layer, as
vanilla. In a game check A/B (each input off, then on), this removes the tan at dusk.
The tints only gray now (`ThinTintFull` neutral, the corduroy at SnowLinear's hue). A closed trail built to a meter draws the full
sheet (`BuildTarget`). Chop leans to the middle, runs long down the fall line on a turned lattice, and is a 6 % step. A warm day
frays any pack's edge (`TrailSnowRules.MeltEdgeFloor`). TrailBatch TB-V1..V4.

## Rebuild triggers
The system queues a trail only when what its ribbon DRAWS changed. There is no blanket timer.
- Shape (`TrailSystem.Version`) or keep-clear points (the placer's per-trail stamp): due after `MinRebuildS`.
- A slide's debris span: polled every `DebrisPollS` of real time. A slide, its clearing, a split or the hazards switch changes the span.
- Look (`TrailRibbonRules.DrawKey`: surface, patchy cover and depth lift per segment): due after `LookRebuildS`.
  This key is coarser than the model's LookKey. LookKey moves at every 5 cm on any segment. It would rebuild a trail under running guns every
  `MinRebuildS`.
  The snow model's LookVersion does not follow the wear. So every `LookPollS` (5 s) of real time, not while paused, the system compares
  each ribbon's DrawKey with the model (r124). A night's grooming then shows as corduroy in the morning. Cost: one key per ribbon.
- The terrain under it: checked every `TerrainCheckS` of real time, NOT while paused (`SimulationSystem.selectedSpeed` 0).
  One Burst job samples each ribbon's signature points (`TrailRibbonRules.SignaturePoints`, 5 per 8 m of spine).
  A trail whose quantized height signature (`TrailRibbonRules.TerrainSignature`) moved is queued, due after `MinRebuildS`.
  A terraform while paused shows at the first check after the game runs again.
- The game's own terrain-change signal is `TerrainSystem.GetTerrainBrushUpdate` (1.7.0f1 `TerrainSystem.cs:2772-2786`).
  It resets its flag when read. So it has one consumer, and it is not ours to take.
  `heightMapSliceUpdated` (`:2644`) is per frame. It also moves for roads and buildings anywhere.

## Build budget: at most ONE main-thread build stage per frame
1. Copy the inputs: the shape from its buffer, the snow segments as a table, and the keep-clear points.
   Hand `TrailRibbonRules.Lay` and `Triangles` to a worker thread (`Task.Run`). The rules are pure and work on private copies.
   They use no entity and no Unity API. They test the keep-clear points per row, only where the points reach it.
2. When the layout is done, schedule the height job as a CPU height reader (not completed).
   A layout that throws on the worker is rethrown here (the one-shot "!!!").
3. On the next frame, the job is done. TerrainSystem completes its readers before it writes (1.7.0f1 `TerrainSystem.cs:3866`).
   Stage 3 waits up to `MaxJobWaitFrames` while the jobs still run.
   Then it uploads the mesh data straight from the job's arrays into a NEW mesh (no managed copy), with its tangents and bounds.
4. On the next frame, swap the mesh onto the ribbon and destroy the old one.
The `[build]` log line names each stage's time.

## Materials
The first build waits for the staged setup. It runs one step per frame:
1. The pixels of the eleven textures on a worker thread (8 x 256 px, and 3 x 512 px for the pile).
2. One texture per frame.
3. One material per frame (the ribbon's four, the pile's two).

Doing all of it inside the first mesh stage costs one very long frame. The `[material]` log line names each step's time.

## Keep-clear
Ribbons keep off a lift station's solid ground (`StationGroundRules`: the floor, pad and walls per station type), so no snow texture
lies on a concrete floor. Until 1.2 they cut a 14 m round hole. They also keep clear of the trail's own props (`SkiRunPropMember`:
guns, masts, `PropClearM`).

No sheet covers a steep bank beside a station (`StationBank`). The game draws a leveled pad's bank sharper than the terrain heights
we read. So a sheet over it is pierced. The read heights have 3.5 m texels, and the drawn ones are finer near the camera.

Poll stagger (r239): the look poll never runs in the frame of the terrain check. It runs one frame later.
Before, both polls ran in the first unpaused frame after a pause.
