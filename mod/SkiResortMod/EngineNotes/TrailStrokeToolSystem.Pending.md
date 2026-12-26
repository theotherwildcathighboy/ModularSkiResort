# TrailStrokeToolSystem.Pending: the trail tool's pending trail

`TrailStrokeToolSystem.Pending.cs` is the partial of `TrailStrokeToolSystem` that holds a released stroke as a pending trail. With "Build on
release" on, that lasts until the same update builds it (EngineNotes/TrailStrokeToolSystem.Direct.md). With it off, this file applies in
full: the trail waits until the player presses Create.

## The pending trail

A released stroke becomes the pending trail (`TrailPending`, pure). Nothing is charged, no tree falls, and no sign or name is made until
Create. A click that draws nothing keeps it.

## A trail in several strokes

A new stroke never drops the pending trail. When a stroke end meets an end of a pending piece, the stroke joins that piece
(`TrailStrokeJoinRules`). Else the stroke is one more piece. Each stroke is one Ctrl+Z step, so Ctrl+Z takes back exactly the last stroke.

- **Meet.** The two corridors touch. The stroke end is within both half widths + 12 m of the piece end (`TrailEditRules.TouchReachM`).
  Or it is within that reach of the piece's last stretch. The stroke must go on from the piece. A stroke that turns back over the piece by more
  than 100 degrees is a new piece. A lift station snap wins over a join.
- **Either way.** Both ends of a piece can be met. A part drawn uphill to the piece's end, or up from its start, joins too. A stroke
  between two pieces joins both into one.
- **Join.** The overlap is cut away. A cubic curve along both directions bridges the gap. The width eases from one stroke to the next over
  half the wider width on each side (10 to 40 m). The points outside that stretch stay as they were. The joint gets a control node.
- **Press on an end.** A plain press on an end node of a pending piece starts a stroke there (it joins the piece), not a node drag.
  Shift+click still joins two pieces there. The wall handles still set the width. An end of a built trail
  works the same way: a plain press draws on from it, and Alt + drag moves it (`TrailEditRules.EndDrawsOn`).
- **Snaps.** A stroke end also snaps onto a built trail or a pending piece's spine where the corridors touch (a branch). The snap holds
  only ahead of or beside the end (`TrailEditRules.Ahead`): a stroke that crossed a trail is not pulled back over it. The stroke's last
  stretch bends onto the snap (`TrailEditRules.SnapRaw`, three times the gap).

## Edits

The pending trail has the built trail's handles and the same pure edit rules (`TrailEditRules`):

- A node drag (the ends snap again).
- The wall width.
- Alt to insert a node.
- Shift+click to split, or to join two pending pieces.
- A right click to take one stroke or edit back, anywhere over the map (as Ctrl+Z).
- Shift+right click to cut the section out.

Each edit is one step. Every step is kept, so no step back takes more than one stroke. With no step left the first stroke itself goes. The
next Ctrl+Z undoes built trails. A right click never does. A graded create that built only some pieces takes the steps with it
(`TrailPending.StepsLost`). Then only Cancel drops the rest.

## Readout

`PendingLive` is the hovered or last edited piece. Its fee is the total of all pieces. It is computed again when the pieces, the dock's
kind or flags, or a pending drag change. `PendingBlock` (`TrailPending.Blocker`) is computed every frame, so the money gate follows the
city. The city limits verdict of a piece is kept while the piece and the land are the same objects (`LandVerdicts`). While a handle is dragged, the dragged piece counts as previewed, so the refusal and the red look follow the drag.

## Create and Cancel

Create is the hub dock's cell (`setDrawRun "create"`) or the Build key through `TrailHotkeySystem`. Every piece goes to
`TrailSystem.RequestCreate` with the dock's kind and flags. The fee, the trees, the sign link and the name are handled there, with one
undo step each. A refused (blocked) Create says why and keeps the pending trail. Cancel (`setDrawRun "cancel"`) discards it.

## Close

Any close runs `Closed()`: Esc (the frontend's Back), another tool, the hub tile, Bowl or Park, or a load. The pending trail is dropped
with one log line. The switch between Trail and Cat track keeps it, with its undo steps (EngineNotes/TrailStrokeToolSystem.Grade.md). It is never saved and leaves nothing behind, because the overlay is drawn per frame.

The map tile purchase keeps the pending trail too, because a refusal sends the player there ("Buy the map tile first"). The vanilla button
sets `MapTilePurchaseSystem.selecting`, which makes `SelectionToolSystem` the active tool with `SelectionType.MapTiles`. ToolSystem then stops
our tool, and `ClosedByStop` sees that tool as the active one. It keeps the pieces and their undo steps and drops the solves. The next start of the
trail tool shows them again. Any other tool drops them (`ToolSystem.EventToolChanged`), but not the selection
tool or the default tool. A hub row's Edit, Bowl, Park and a load drop them too. A graded create that waits for its report is not
kept. The purchase ends in the default tool, so the player opens the trail tool again. Not proven in the game.

## Look

The pending trail uses the vanilla tool preview tint: `RenderingSettingsData.m_HoveredColor`, the color `AreaBorderRenderSystem` gives a
Temp area. It uses `m_ErrorColor` while Create is blocked. It draws as a translucent corridor with dashed walls and the band-colored spine
on top. A built trail draws solid white walls and no fill, so the two never look alike. The in-world ribbon appears only at Create.
