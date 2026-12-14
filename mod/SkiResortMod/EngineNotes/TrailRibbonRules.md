# TrailRibbonRules: the trail ribbon's layout and textures

The rules are pure (Unity.Mathematics only). So `tests/TrailBatch` lays ribbons and writes texture previews headless (TB-R*).
`TrailRibbonSystem` samples the terrain under the plan (a Burst job). It turns the plan into a mesh with one submesh per surface.

## Geometry
- Rows lie every `RowStepM` of arc along the spine. Columns are even across the full width, at most `MaxColumnSpacingM` apart.
- Each vertex is lifted straight up over the terrain. The drape section explains why not along the terrain normal.
- The lift is `EdgeLiftM` at the drawn outline and outside it. In the middle it rises to `BaseLiftM` plus a depth term. The trail's
  `OverlapBiasM` adds to it.
- The lift tapers over `FeatherM` inside the outline's wall and thin-snow terms. It tapers over `EndTaperM` inside the ends.
- The lift drops to `EdgeLiftM` near a keep-clear point (a lift station, a gun or a mast base). So no buried pedestal shows and no
  bright sliver stands at the station. The lift is never 0, because 0 flickers against the ground.
- The terrain's world normal is the vertex normal. So banks show no faceting.
- UVs are meters along and across the trail over `TileM` (two groomer passes). So the corduroy keeps its scale at any width.
  The corduroy runs down the fall line, because the spine is the fall line of a trail.

## Cells and surfaces
Each quad between two rows and two columns gets one surface from the segment under it. The surfaces are Groomed (corduroy), Packed
(worn or never groomed), Icy, and Debris (a slide's buried stretch). All surfaces are opaque. So there is no sorting, no transparency
overdraw and no alpha fringe.

The game does not save the natural snow. After a load, until the game's first snow-map read, an open trail draws at least its open bar
(`ProvisionalDepthM`, through `SegmentOf`). So the first build is not all holes. The skiers' depth table reads the same depth. Host
gate: TB-NL8.

## Natural trails over the game's snow
A natural trail shows the game's own snow. `NaturalLookOf` gives the natural look of a trail kind:
- `NaturalSheet` draws the Natural surface. Only a groomed trail before its first grooming pass uses it.
- `NaturalNone` is the look of a natural trail. Nothing draws, but a slide's bed. `BareField` takes the slide's distance into the
  outline field. So the bed gets its own outline and skirt. All of it is Debris.
- `NaturalMarks` is a developer switch for an A/B test. The skier chop and the ice patches draw too. `BareField` takes the state
  field (`StateValue` 1 and more) into the outline field. So each patch gets an outline and a skirt.
- The marks lie at `EdgeLiftM`. So no wall shows where a patch ends.
- Within `MarkFringeM` of the trail's outline, the chop and ice terms drop by up to 1. At the outline no mark draws. So the marks thin out,
  and the trail's edge does not show.
- In these two looks the Natural surface never draws. A sliver at a band line goes with it.

## Outline
The outline is one smooth field per vertex, in meters. It is positive where snow draws. It is the minimum of four terms.
- The wall: the distance inside the wall, less a wobbling inset of `WallInsetMinM` to `WallInsetMaxM`. The wobble is two octaves of
  1-D value noise along the spine.
- The ends: the same across the trail.
- The snow (thin snow): a 2-D value noise against the cover by depth. So patches are smooth blobs and a bare stretch ends on a wavy line.
- The keep-clear circles: the distance less the radius.

Wall, end and keep-clear meet through a smooth minimum (`CornerRoundM`). So corners are round.

Each cell's two triangles are clipped at the field's zero. This is marching triangles. It is exact for the linear field on a triangle
and has no saddle case. So the drawn outline is a polyline with a point on every grid edge it crosses (about every 1-2 m), never a step.

Every outline segment folds down `SkirtDepthM` under its lift (a skirt in the same surface, with the same normal). So the terrain
never bites into the edge. Host gates: TB-R13.

A cell takes its other diagonal when the default misses a round hole's center by more than `DiagonalErrorM`.

Each end of a trail is a half circle of the end's half width (`EndCapRadius`, `EndCap`). It is drawn inside the trail's square end,
so no unfelled tree stands in it. The felling footprint (`RunSourceRules.TrailRing`) keeps square ends. Host gates: TB-R12h, TB-R14, TB-R15.

## Textures
The textures are procedural, RGBA32 and linear.
- Corduroy albedo: snow albedo 0.88 with the vanilla snow's cool tint. A +-3 % stripe per groomer pass reads at 250 m. Groove bottoms
  are a touch darker.
- Corduroy normal map: strong grooves every `GroovePitchM` across.
- Packed normal: low chopped bumps.
- Icy albedo: gray-blue, never darker than 0.78.

## Slides: the bed and the debris
- The slide look (`AvalancheLookRules`) is the fourth surface. It draws a slide's scoured bed and track, flat at `BedLiftM`.
  It is split on the zero of `AvalancheLookRules.Distance` (crown, flanks, track, deposit, toe). `Lay` takes a `SlideLook`.
  The crown step and the debris pile are separate relief objects (`AvalancheLookRules.Curb` and `Pile`).
- The debris span still shapes the bed. The cells of the span take the fourth surface (the Debris slot, now the bed look). The debris
  distance (`DebrisDistance`: meters inside the span, smooth ends across the trail) splits each clipped triangle on its zero. One part is
  bed and the other part is snow. They share one line, so there is no step. Every field is read at the vertex position.
  Host gates: TB-R12b to TB-R12g.
- The span ignores the bare-ground and thin-snow holes, because a slide buries what lay there. It keeps the keep-clear circles.
- Debris sides wave `DebrisSideMinM` to `DebrisSideMaxInsetM` inside the walls (`DebrisSide`: two seeded waves, never a straight run).
  They meet the head and the toe through a smooth minimum (`DebrisRoundM`). So the bed never reads as a patch cut straight under a
  neighbor ribbon. The head stays ragged. The toe pulls back toward the walls (`DebrisToeBackShare`), so a slide wider than it is long
  ends on a lobe. Host gates: TB-R12h.
- An earlier design laid the debris as a fifth look with a lumpy lift, vertex jitter and gaps. `Lay` no longer does this: it has no
  jitter, no lumps and no gaps. `DebrisJitter`, `DebrisLiftMinM`, `DebrisLiftMaxM` and `DebrisGapDistance` have no caller. The
  gap constants (`DebrisGapShare`, `DebrisGapCellM`, `DebrisGapMarginM`) and the debris textures (`DebrisAlbedo`, `DebrisNormal`)
  remain for the tests of the blob and its previews.


## Drape
`TerrainUtils.SampleHeight(ref data, pos, out normal)` (1.7.0f1 TerrainUtils.cs:139-157) returns the normal of the heightmap space.
The normal is `normalizesafe(float3(h00 - h10, 1, ...))`, with raw 16-bit height steps over one texel.

The default height scale is 4,096 m (TerrainSystem.cs:2422). So a step is 1/16 m. A texel is 3.5 m (4,096 texels over 14,336 m,
TerrainSystem.cs:2749-2750). So the slope reads 56 times steeper than the world's. On a 30 % slope the normal tilts 86.6 degrees.

A lift along that normal goes almost sideways. The ribbon would keep only 0.27-0.38 of its lift above the ground on 5-50 % slopes.
So the lift is vertical. No vertex moves in plan, so no triangle can turn over. The shading normal is the world normal
(`WorldNormal`).

The ribbon's triangles are planar over vertices up to 3.2 m apart. The terrain is bilinear over 3.5 m texels, with kinks at every
texel line. Where the terrain bulges over a triangle's chord by more than the lift, it still shows through. So `SagNeed` raises each
top triangle's corners. It raises them until the triangle clears the terrain by `SagClearanceM` at probe points (the edge
quarters and the centroid), at most `SagMaxM`. Host gates: TB-R14.

## Tangents and bounds
`Mesh.RecalculateTangents` and `RecalculateBounds` are the slowest main-thread stage of the ribbon build. So the same math as the
engine's runs in a Burst job behind the drape (`MeshFrameJob` in `TrailRibbonSystem`). In the test host it runs as `Tangents`.
The math takes per triangle the direction of +u and +v. It sums them per vertex and makes them square to the normal.
