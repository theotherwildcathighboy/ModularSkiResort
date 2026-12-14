# BuildDock.tsx: the dock's layout, cell builders, key hints and view toggle

## Layout

While a tool runs, the dock takes the tile row's place and height. It holds the active tile at the left (a click stops the tool), a
hairline, then `DOCK_ROWS` rows of labeled cells with the label on the left and the control on the right (`hubRules.dockLayout`). Cells
past two rows go to a second page behind the "More options (n)" fold (`dockMore$`), so the dock never grows and never scrolls. A second
page that would hold only facts is dropped instead, so the fold always opens an option.

## Cell builders

There is one cell builder per tool: trail, bowl, park, cat track, trees, planner, lift line, the signs, and a vanilla tool's facts. The
merge overlay has none. A lift station or a lift line adds the Type row: one chip per complete lift type, locked while a line is drawn.

## Key hints and the view toggle

The key hints list the tool's mouse actions and keys (`hubRules.toolKeyHints`) with the player's own chords (C# `keyHints`). An
unbound action has no hint, and the hub never prints a default.

The view toggle (Slope colors) sits at the end of the status row in every state. Mergeable buildings is not a toggle here: it is the
Lodges family's Merge tile.
