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
never bites into the edge.

A cell takes its other diagonal when the default misses a round hole's center by more than `DiagonalErrorM`.

Each end of a trail is a half circle of the end's half width (`EndCapRadius`, `EndCap`). It is drawn inside the trail's square end,
so no unfelled tree stands in it. The felling footprint (`RunSourceRules.TrailRing`) keeps square ends. Host gates: TB-R13.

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
- The debris blob and toe are still laid for the deposit (`DebrisSide`, `DebrisSpan`). Its lift, jitter, lumps and gaps are not laid.
  `DebrisGapDistance`, `DebrisAlbedo` and `DebrisNormal` remain for the tests of the blob and its previews.
- Debris is the fifth look. It covers the stretch a slide buried (the span of `SkiTrailHazard` along the spine, passed to `Lay`
  as `debris`). It is opaque and procedural.
  - The span's vertices lift `DebrisLiftMinM` to `DebrisLiftMaxM` over the packed lift. A lumpy field sets the lift (value noise
    plus a hash per vertex). The lump part grows toward the downhill toe.
  - The vertices are jittered (`DebrisJitter`, 0.15 of a cell). A jitter of a third could fold a triangle. So no lattice shows.
  - The span ends wobble across the trail. The toe runs 1-3 rows further in the middle than at the walls. The head is ragged inward at
    the walls. A few gaps are left empty.
  - The lift ramps over `DebrisRampRows` rows at each end. It tapers at the walls and the ends as the snow does.
  - The span ignores the bare-ground and thin-snow holes, because a slide buries what lay there. It keeps the ragged walls and the
    keep-clear circles.
  - The debris texture is jittered, rotated blocks of two sizes (a Worley-style field, not a lattice). It has dirt streaks along the
    fall line and an albedo mean of about 0.72.
  - A trail without a slide lays exactly as without debris.
- Debris outline: a second field per vertex, the debris distance (`DebrisDistance`), splits each clipped triangle on its zero. The
  distance is meters inside the span, with smooth ends across the trail. One part is debris and the other part is snow. They share
  one line, so there is no step.
  - The gaps are smooth blobs of a 2-D noise in the outline field. They cover `DebrisGapShare` of the span.
  - There is at most one wobbly circle per `DebrisGapCellM` square. It lies wholly `DebrisGapMarginM` inside the span and off the
    walls. So no gap is ever a sliver.
  - The lift tapers into the gaps as at a wall.
  - Every field is read at the jittered vertex position. So the jitter never shows in an edge. Host gates: TB-R12g.
- Debris sides wave `DebrisSideMinM` to `DebrisSideMaxInsetM` inside the walls (`DebrisSide`: two seeded waves, never a straight run).
  They meet the head and the toe through a smooth minimum (`DebrisRoundM`).
  - The result is an irregular round blob. So the debris never reads as a patch cut straight under a neighbor ribbon.
  - The head stays ragged.
  - The toe pulls back toward the walls (`DebrisToeBackShare`). So a slide wider than it is long ends on a lobe.
  - Host gates: TB-R12h, TB-R14, TB-R15.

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
top triangle's corners. It raises them until the triangle clears the terrain by `SagClearanceM` at `SagProbes` points (the edge
quarters and the centroid), at most `SagMaxM`. Host gates: TB-R14.

## Tangents and bounds
`Mesh.RecalculateTangents` and `RecalculateBounds` are the slowest main-thread stage of the ribbon build. So the same math as the
engine's runs in a Burst job behind the drape (`MeshFrameJob` in `TrailRibbonSystem`). In the test host it runs as `Tangents`.
The math takes per triangle the direction of +u and +v. It sums them per vertex and makes them square to the normal.
