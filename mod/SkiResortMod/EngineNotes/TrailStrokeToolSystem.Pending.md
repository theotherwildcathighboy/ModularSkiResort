# TrailStrokeToolSystem.Pending: the trail tool's pending trail

A stroke of the trail tool is never built on release. `TrailStrokeToolSystem.Pending.cs` is the partial of `TrailStrokeToolSystem` that
holds the stroke as a pending trail until the player presses Create.

## The pending trail

A released stroke becomes the pending trail (`TrailPending`, pure). Nothing is charged, no tree falls, and no sign or name is made until
Create. A new stroke replaces the pending trail, and one Ctrl+Z step brings the old one back. A click that draws nothing keeps it.

## Edits

The pending trail has the built trail's handles and the same pure edit rules (`TrailEditRules`):

- a node drag (the ends snap again);
- the wall width;
- Alt to insert a node;
- Shift+click to split, or to join two pending pieces;
- a right click to remove the piece;
- Shift+right click to cut the section out.

Each edit is one Ctrl+Z step. Ctrl+Z with no step left discards the stroke itself; the next Ctrl+Z undoes built trails.

## Readout

`PendingLive` is the hovered or last edited piece; its fee is the total of all pieces. It is computed again when the pieces, the dock's
kind or flags, or a pending drag change. `PendingBlock` (`TrailPending.Blocker`) is computed every frame, so the money gate follows the
city.

## Create and Cancel

Create is the hub dock's cell (`setDrawRun "create"`) or the Build key through `TrailHotkeySystem`. Every piece goes to
`TrailSystem.RequestCreate` with the dock's kind and flags, and the fee, the trees, the sign link and the name are handled there, with one
undo step each. A refused (blocked) Create says why and keeps the pending trail. Cancel (`setDrawRun "cancel"`) discards it.

## Close

Any close runs `Closed()`: Esc (the frontend's Back), another tool, the hub tile, a mode change, or a load. The pending trail is dropped
with one log line. It is never saved and leaves nothing behind, because the overlay is drawn per frame.

## Look

The pending trail uses the vanilla tool preview tint: `RenderingSettingsData.m_HoveredColor`, the color `AreaBorderRenderSystem` gives a
Temp area, and `m_ErrorColor` while Create is blocked. It draws as a translucent corridor with dashed walls and the band-colored spine on
top. A built trail draws solid white walls and no fill, so the two never look alike. The in-world ribbon appears only at Create.
