# CardRow.tsx: how a list opens a card

## One box and one mark

A card opens under the row of its thing. The row and the card stand in one box with the focus tint (`.cardOpen`). The row starts with the fold
arrow (`CardMark`). A row without an arrow opens nothing. A second click on the row closes the card. The Trails and Lifts views use `CardRow`.
The Buildings view has pages, so its box is a `.pagerGroup` and its rows stay rows of the page (fit.tsx `pagerRows`).

## The last row

`CardButtons` has one order: the Close check box, Edit, what only this card has, Delete. Delete takes two clicks within 4 s. Unmerge of a building
takes the place of Delete, because it gives no money back. The card beside the game's own panel uses the same row.

## The place of the list

The Trails and Lifts views scroll. `useOpenCard` keeps the rows where they are:

- It measures the old list during the render that changes the pick. At that time the old list is still on the screen.
- A card closes, or its thing is deleted: the rows stay. Only when the row had gone out at the top does its place come back in
  (`hubRules.scrollAfterClose`).
- Another row is clicked while a card above it is open: the clicked row stays under the mouse.
- Then the card comes into sight with the smallest move (`hubRules.scrollToCard`). A card higher than the view starts at its row. This waits until the
  row and the card stood still for three frames. A folded group opens one frame later, and Gameface measures the last frame it drew.
- The same trail after an edit has a new entity in the same place. The list does not move then.

The game's Scrollable has two boxes, and the inner one scrolls (`.scrollable .content`, index.css, 1.7.0f1). Its class name can change with a patch.
So the hook takes the box around the list with the most out of sight.
