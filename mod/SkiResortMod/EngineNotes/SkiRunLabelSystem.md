# SkiRunLabelSystem: how run names are drawn flat on the ground, reusing the district-label machinery (Game.dll 1.6.0f1 baseline)

The system writes the name of each of our runs flat on the ground at the run's center. The name uses the piste-map color of its difficulty. It shows at the
zoom range where the piste map reads. The names fade in and out like the district names. The default is on (option `ShowRunNamesOnTheHill`).

## Which mechanism

Vanilla's district / street names are NOT one reusable "label" service:

* Streets (`Game.Rendering/AggregateMeshSystem`, `NetLabel` prefab) and districts (`AreaBufferSystem` name mesh, `DistrictPrefab`)
  each build a per-entity `LabelVertex` buffer (a TextMeshPro text mesh, `AreaBufferSystem.UpdateLabelVertices` :1010-1196). They draw it
  with a per-area-type NAME material (`AreaTypePrefab.m_NameMaterial`, set up :816-821, drawn `AreaRenderSystem` :81-100).
* The area path cannot be pointed at a run, for these reasons:
  * Runs are Surface areas.
  * The `LabelVertex` / `LabelExtents` buffers exist only in the `DistrictPrefab` archetype (DistrictPrefab.cs:30-31).
  * `UpdateLabelVertices` walks EVERY area of the type and indexes the buffer accessor (:1033-1036). This would need the buffer on every
    building's grass sub-area.
  * The color is one `AreaNameData` per PREFAB (:481-492), not per run.
  * The name material belongs to the vanilla Surface `AreaTypePrefab`.
* `OverlayRenderSystem.Buffer.DrawText(entity, pos, cameraFace)` (:189-198) is the public text path (`GuideLinesSystem` uses it for
  water-source names). It has no color, no scale (the matrix is TRS(pos, identity, 1), :193) and no ground orientation.

## What is reused

This system builds its labels the way those two do and reuses everything below the per-entity buffer:

* The game's own TextMeshPro text mesh and font: `OverlayRenderSystem.GetTextMesh()` (:641), the same size / alignment settings
  (:708-712, `AreaBufferSystem` :1017-1019), the same mesh copy (`FillMeshFromTMPMeshInfo` :674-698).
* The game's own overlay TEXT material (`OverlayConfigurationPrefab.m_TextMaterial`, as `GetOverlayTextMaterial` :1147-1153) with the
  font atlas copied across (`OverlayRenderSystem.CopyFontAtlasParameters` :667-672).
* The district labels' geometry: `AreaUtils.CalculateLabelRotation` (flat on the ground, reads along the camera's right,
  AreaUtils.cs:115-119) and `AreaUtils.CalculateLabelScale` (sqrt(distance x 0.001), :126-129): the same size-by-distance rule.
* The district labels' anchor: `Geometry.m_CenterPosition` (`AreaUtils.CalculateLabelPosition` :121-124). `GeometrySystem` computes it
  as the point INSIDE the area that is furthest from every edge (Game.Areas/GeometrySystem.cs:520-585, the best
  `CheckCenterPositionCandidate`), so a concave run's label never lands outside it. The catalog row already carries it
  (`RunRow.CenterX` / `CenterZ`). y is the terrain height + `LiftM`.

What is ours: the per-run mesh (color and fade in the vertex colors), the fade rule and the draw (`Graphics.DrawMesh`, the camera of the
game). The fade rule is `RunLabelRules.FadeAlpha`. The vanilla district fade is inside its shader, which the decompile does not show.

## Gates (cheapest first)

* Option `ShowRunNamesOnTheHill`.
* Game mode armed.
* `RenderingSystem.hideOverlay`. Photo mode / screenshot hides the district names the same way (`AreaRenderSystem` :81).
* The fade: with zoom outside the range, the system draws nothing and rebuilds nothing.
* A tool working on runs:
  * If the area tool holds one of our run prefabs, or the tree (glade) tool is active, no labels draw at all.
  * If any other tool has Temp copies of runs (i.e. an edit of an existing run), only that run's label is skipped.

* The district panel's name toggle (r124): the city district row can be on "Marker only" (`DistrictVisibilitySetting.m_Mode`,
  `DistrictVisibilityUtils.IsNameVisible` at 1.7.0f1). Then the district names hide, and the run names hide too
  (`VanillaNameScale.NamesShown`).

Color: the overlay text material reads the vertex colors as LINEAR values. The band's sRGB color goes in through
`RunLabelRules.VertexByte` (r124). Without it the European red 214,48,40 drew as salmon 236,120,110 (measured on the r120 shots).

## The cache

The system rebuilds the cache only when both of these conditions hold:

* The catalog moved (`SkiRunCatalogSystem.Revision`, or `Rebuilds`). `Rebuilds` is there because a pure move of a run keeps the Revision
  hash, and every catalog rebuild refreshes the rows' centers.
* The labels are about to be drawn.

The open hub's heartbeat rebuilds the catalog every 2 s, so a rebuild must be cheap. A label is placed again (`RunLabelRules.Place`) only
when its outline array or its center moved. The catalog keeps the same array until then. Measured 2026-12-21 before this rule: 50 to 65 ms per
rebuild with two bowls, because `DeepestPoint` tested 1152 samples against every edge of a bowl's ring.

A rebuild reads the rows (entity, name, band, center, outline), samples the terrain once per label, and rebuilds a label's text mesh only
when its (clean text, band) changed. The fade is vertex alpha. The system rewrites it for every label only when the quantized step moves.

The slope and the height under a name (`LabelLie`) stay in `RunLabelGround` until the next rebuild. One read takes 39 terrain heights.
The answers are kept per text size, 16 sizes per doubling, and mixed between two sizes. So a zoom shows no jump. ResortBatch LG-1 to LG-3 compare
this with a read in every frame. On rough ground the height differs by less than 0.2 % of the text's length, and the tilt by less than 0.1 degree.
The game has no signal for a changed height. So one name per frame, in turn, reads its ground again, and every name while the terrain tool is active.
That read takes the height of the center again too (`RunLabelGround.Renew`). So a name comes down when a road or a lot lowers the ground under it.
A name with no direction faces the camera. It reads its ground in each frame in which the camera turns.

## Phase and cost

Phase: Rendering, but NOT anchored to `OverlayRenderSystem` (nothing is written to its buffers: this is `Graphics.DrawMesh`).

Cost:

* Option off / out of zoom range / hidden = a bool read, a zoom read and a return.
* Drawn and unchanged = one DrawMesh per label within the cull radius (`RunLabelRules.CullRadius`), a few dozen on a big resort
  (UNVERIFIED, expected well under 0.1 ms).
* A rebuild = one pass over the rows + one TMP text mesh per changed label (UNVERIFIED, expected ~0.05 ms per label).

## Logs

* `SkiRunLabelSystem created`
* ONE INFO line per load (ARMED), and one with the label and outline render queues
* one WARN if the overlay text material is missing
* a one-shot `!!!` that switches the labels off until the next load

Nothing logs per frame, per rebuild or per label.

## Fit across the trail, over the outlines

Without a fit, names on narrow trails in wide views would smear into the trail outlines. The zoom scale
(`AreaUtils.CalculateLabelScale`, Game.Areas/AreaUtils.cs:127-132 at 1.7.0f1) grows with distance, so in a wide view a name grows wider
than a narrow trail. Three rules prevent it:

* A rebuild measures the clear width across the trail at the label (`RunLabelRules.AcrossAt`, a chord square to the text). It
  moves the label to the middle of that chord. A label with no direction keeps its spot: twice the distance to the nearer side, least of 8 chords.
* A draw fits the text height plus 0.25 of it on each side inside the outline. The outline's inner half is half of
  `PisteMapRules.OutlineBaseWidthM` x the zoom width scale. Under 0.5 of the zoom scale the label hides. It shows again from 0.6, so it
  does not blink at the limit. `StateText` names the count hidden as too narrow.
* The label material takes the render queue after the overlay curves (`RunLabelRules.QueueAbove`, as `ResortPlanLabelSystem`).
  One more INFO line per load names both queues.

## The game 1.7 label curve

Game 1.7 changed `AreaUtils.CalculateLabelScale` (Game.Areas/AreaUtils.cs:127-132 at 1.7.0f1, :126-129 at 1.6.4f1):

* 1.6: `max(0.01, sqrt(d x 0.001))`. A name gets smaller on screen as the camera moves away.
* 1.7: `(0.03 + min(d, 2100) x 0.001222) x saturate((6500 - d) / 500)`. A name keeps its size on screen out to 2100 m. Then it gets
  smaller. From 6000 m to 6500 m it shrinks to nothing.

The system calls the game's function, so the names already follow the 1.7 curve. District names in 1.7 also take
`DistrictVisibilityUtils.GetLabelScale`: 1.0 for a district of 20000 m2 or more, and 0.7 for a smaller one. They also take the player's
name scale from the district visibility panel (0.5 to 2, default 1). `AreaBufferSystem` multiplies the label vertices by these values (:543, :576).
At the old factor of 0.7, a run name at 1000 m would be 25 % larger than at 1.6. At 2000 m it would be 75 % larger. `RunLabelRules.NameScaleK`
(0.56) gives the 1.6 size at `MidZoomM` (1000 m). The plan labels use `PlanNameScaleK` (0.48, was 0.6) the same way.

| camera distance (m) | 250 | 500 | 1000 | 2000 | 4000 | 6000 |
|---|---|---|---|---|---|---|
| vanilla 1.6 label scale | 0.500 | 0.707 | 1.000 | 1.414 | 2.000 | 2.449 |
| vanilla 1.7 label scale (a large district) | 0.336 | 0.641 | 1.252 | 2.474 | 2.596 | 2.596 |
| run name at 1.6 (0.7) | 0.350 | 0.495 | 0.700 | 0.990 | 1.400 | 1.715 |
| run name, 1.7 curve at 0.7 | 0.235 | 0.449 | 0.876 | 1.732 | 1.817 | 1.817 |
| run name now (0.56) | 0.188 | 0.359 | 0.701 | 1.385 | 1.454 | 1.454 |

The zoom fade (`FadeAlpha`) hides the names above a camera zoom of 4000 m. A 1.7 name keeps its size
on screen, so it is still readable there. The fade ends before vanilla starts to shrink district names.
The system draws no label where the vanilla scale is 0 (6500 m or more from the camera). It does not count that label as too narrow
(`InLabelDistance`). The outline clearance (`StrokeInside`) uses the 1.7 line width of the piste map at the distance of the label.
The fit rule: a 0.25 gap, hidden under 0.5, back from 0.6. A 1.7 name keeps its size on screen, so in a wide view
a name needs a wider trail. Example: a text height of 20 local units. At 1000 m, the name hides on a trail under 13.8 m
(14.5 m at 1.6). At 2000 m, the limit is 28.6 m (22.9 m at 1.6). At 4000 m, it is 36.2 m.

The player's district name scale also sizes the names. It is the name size slider of the 1.7 district visibility panel (0.5 to 2,
default 1). Vanilla keeps it in the `DistrictVisibilitySetting` buffer of the city entity, one row per district type, and multiplies the
district names by it. `VanillaNameScale` reads the CityDistrict row once per drawn frame. With no city, no buffer or no row, the value is 1.
`RunLabelRules.PlayerNameScale` clamps it to 0.5..2. The run names and the plan labels multiply their size by it. A larger name needs a
wider trail, so FitLabel hides more names at 2. The dev state text names the value ("x the district name scale").

The halo of the text is the game's overlay text shader. Its properties are not in the decompile, so the mod does not change it.

## How a name sits on its run

The name lies along the run and tilts with the slope like a road name, never upside down (`RunLabelRules.LongAxis`, `ReadsFlipped`,
`TextBasis`). A curved run takes its direction at the label (`CurvedAnchor`). A run with no clear direction faces the camera. The name sits
halfway across the trail and fits between its sides with a gap (`RunLabelRules.AcrossAt`, `FitLabel`). A trail too narrow on screen for its
name hides the name. The fit holds along the whole text, and a spot off the run moves to the run's deepest point (`RunLabelRules.Place`).
The name draws over the piste map outlines (`RunLabelRules.QueueAbove`, as the plan labels do).

The name uses the piste-map color of the difficulty. At night (`SkiDarkSignalSystem`), a black or double-black name reads light
(`RunLabelRules.LabelRgb`). It shows in the zoom range where the piste map reads, and it fades in and out like the district names. The
outline clearance uses the piste map's 1.7 line width at that distance.

## Trail names follow the drawn snow

With the hub open every name shows (the planning view). With the hub closed, the names follow the snow (`RunLabelRules.NameShow`).
A bowl has no ribbon: its name shows while the bowl is open or has 5 cm of measured snow (`BowlHasSnow`).

A trail's name follows its drawn snow. It fades with the ribbon of a trail that is closed for lack of snow, and it disappears with the
ribbon (`TrailRibbonSystem.LabelShowOf`, `TrailRibbonRules.LabelAlpha`). So a spring thaw leaves no name on the grass. A trail whose guns
build its base keeps its ribbon and its name. With "Snow on trails" off, every name stays.
