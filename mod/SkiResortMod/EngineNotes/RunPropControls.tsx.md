# RunPropControls.tsx: the rows of a picked trail or run area

The trail tool's draw rows (Shape, Groomed, Snowmaking, Night lights, Signs) and the park palette are in the build dock (BuildDock.tsx).
The rows here are the per-trail ones, and they use the dock's words.

## A picked trail (RunRow.trailKind > 0)

1. The card of the trail (TrailCard.tsx, notes in RunList.tsx.md). Groomed, Snowmaking and Night lights are the row's toggles.
2. The fold Settings with the next three rows. Its heading says Closed, Graded road or Terrain park when one of them applies.
3. Ground (`setTrailGround`): As it is, Graded road or Dig only, not for a bowl. The tooltip has the price (`roadCost`, `digCost`). On a graded
   road Dig only is off, because the trail does not save which of the two it is. A refusal shows its reason at the top of the card.
4. Signs On / Off (`setTrailSigns`): the trail's generated signs. A bowl carries none.
5. A groomed trail then has Terrain park On / Off (`setTrailPark`). While it is on, the facts line of the park follows. What keeps
   the park back is a problem line on the open part of the card (`ParkProblems`). Then
   Features follows: Edit, Auto line and Remove all. Edit (`editParkFeatures`) opens the park mode of the trail tool on this trail,
   with the palette below.
6. The last row (`CardButtons`). Close trail is a check box (`setTrailClosed`) on any trail kind, and C# owns the value (`RunRow.closed`, the saved
   FlagClosed). Edit (`editTrail`) opens the trail tool in the trail's mode and flies the camera to it. A second click closes the tool. Connect
   stands there while a loose end has a trail in reach. Undo stands there while the last undo step is this trail's (`undoTrail`). The last
   button is `deleteTrail`, which refunds the trail.

## A picked 1.0.x run area (trailKind 0)

A run area shows its card, then the spacing sliders. It has no Reshape, because no hub path paints a 1.0-style area. An old cat track
has the button for `deleteCatTrack`, which does not refund it.

The spacing values are C#'s (`RunRow.gunSpacingM` / `lightSpacingM`: the spacing in meters, 0 = off, -1 = the area carries none).
