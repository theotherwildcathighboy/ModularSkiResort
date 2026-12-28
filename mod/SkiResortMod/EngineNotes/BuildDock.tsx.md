# BuildDock.tsx: the dock's layout, cell builders, key hints and view toggle

## Layout

While a tool runs, the dock takes the place and the height of the tile row. At the left it holds the active tile. A click on
that tile stops the tool. A hairline follows, then `DOCK_ROWS` rows of labeled cells (`hubRules.dockLayout`). Each cell has the label
on the left and the control on the right.

Cells past two rows go to a second page behind the "More options (n)" fold (`dockMore$`). So the dock never grows and never scrolls.
The dock drops a second page that holds only facts. So the fold always opens an option.

## Cell builders

There is one cell builder per tool: trail, bowl, graded road, park features, trees, planner, lift line, the signs, and a vanilla tool's facts.
The merge overlay has no cell builder. A lift station or a lift line adds the Type row. This row has one chip per complete lift type.
It is locked while a line is drawn.

The first row of the trail tool (`headCells`) shows Create and Cancel while a trail waits. Else it shows the Shape chips: Trail, Graded road, Dig only
and Bowl. A trail's second row holds Keep to (Any, or a rating symbol of the player's run grading) and the Groomed and Snowmaking
toggles. These two carry the signs of the trail list: the two words would need 60 rem more than the row has at text size 1.0.
Night lights and Signs share a cell behind the fold. A lit chip is on. A lit rating symbol has a light outline, so a blue square keeps
its contrast. The two pages hold eight single cells. A picked trail takes the whole dock (`pickedCells`): its name with Delete, then Split, Cut, Add point, Park and Trees. A trail that can be brought to an easier rating also has Regrade beside Delete. It is off when that cannot be done, and its tooltip says why. After a click on it, the second row holds the plan with Build and Back (EngineNotes/TrailRegrade.md). The options of new
trails are back after a click on the ground. Park opens the park features of a groomed trail. That page starts with the trail's name and Done. The acts of the bar have no tooltip: the lit act says beside the cursor what to click.

## Key hints and the view toggle

The key hints list the mouse actions and keys of the tool (`hubRules.toolKeyHints`). They show the player's own chords (C#
`keyHints`). An unbound action has no hint, and the hub never prints a default.

The view toggle (Slope colors) sits at the end of the status row in every state. Mergeable buildings is not a toggle here. It is
the Merge tile of the Lodges family.
