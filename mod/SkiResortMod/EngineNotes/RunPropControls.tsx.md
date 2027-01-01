# RunPropControls.tsx: the rows of a picked trail or run area

The trail tool's draw rows (Shape, Groomed, Snowmaking, Night lights, Signs) and the park palette are in the build dock (BuildDock.tsx).
The rows here are the per-trail ones, and they use the dock's words.

## A picked trail (RunRow.trailKind > 0)

1. The name line carries Edit and the trash. Edit (`editTrail`) opens the trail tool in the trail's mode and flies the camera to it. A
   second click closes the tool. It has no tooltip. The trash (`deleteTrail`) refunds the trail.
2. The card of the trail (TrailCard.tsx, notes in RunList.tsx.md). Groomed, Snowmaking and Night lights are the row's toggles.
3. The fold Settings with the next rows. Its heading says Closed, Graded road or Terrain park when one of them applies.
4. Close trail: a check box (`setTrailClosed`) on any trail kind. C# owns the value (`RunRow.closed`, the saved FlagClosed).
5. Ground (`setTrailGround`): As it is, Graded road or Dig only, not for a bowl. The tooltip has the price (`roadCost`, `digCost`). On a graded
   road Dig only is off, because the trail does not save which of the two it is. A refusal shows its reason under the name line.
   The name line has Undo while the last undo step is this trail's (`undoTrail`).
6. Signs On / Off (`setTrailSigns`): the trail's generated signs. A bowl carries none.
7. A groomed trail then has Terrain park On / Off (`setTrailPark`). While it is on, the facts line of the park follows. What keeps
   the park back is a problem line on the open part of the card (`ParkProblems`). Then
   Features follows: Edit, Auto line and Remove all. Edit (`editParkFeatures`) opens the park mode of the trail tool on this trail,
   with the palette below.

## A picked 1.0.x run area (trailKind 0)

A run area shows its card, then the spacing sliders. It has no Reshape, because no hub path paints a 1.0-style area. An old cat track
keeps its trash (`deleteCatTrack`), which does not refund it.

The spacing values are C#'s (`RunRow.gunSpacingM` / `lightSpacingM`: the spacing in meters, 0 = off, -1 = the area carries none).
