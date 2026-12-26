# LiftRiders.tsx: the picked lift's rider rows

`LiftRiderRows` draws the picked lift's rows in the Lifts view's context area. There is one context area, and it is empty while no
lift is picked (the Runs view uses the same idiom).

## Close lift and Edit

Close lift is a check box, because an on / off feature is a ToggleAct. C# owns the value (`LiftRiderCount.closed`, the saved
SkiLiftService choice). A click sends `!closed`, and C# answers by pushing the value. The row's right end says Closing (skiers still
ride to the top) or Closed (LIFT_SERVICE) in a fixed-width cell. The tooltip adds the line's fate. When two or more lifts load at the
base station, it also says that the choice closes all of them. Two rows give the upkeep of this lift while it runs and while it is closed
(`LiftRow.costRunning` and `costClosed`). `costMonth` stays the price it pays now. The check box is drawn only for a complete lift with a base station.

Edit sits at the right end of the same row, on every picked lift. It opens the lift tool on this lift (`editLift`: the lift-line tile's
entry, whose first step is the section redo), and the camera flies there. It is lit while that tool is on from this Edit, and a click
then closes it (`liftLineToggle`). LiftsView owns the state (`LiftEdit`). A picked lift that C# lists no count for (no base station, or
the riders off) shows this row alone (`LiftEditRow`).

## Day counts and names

Five data rows follow: Riding, Skiing, In line, On the way and Wait (`DayCounts`). Riding counts the skiers on the carriers. Skiing
counts the skiers on a run after the lift. In line counts the skiers who stand in line, plus the held skiers. On the way counts the
skiers who walk, or who are hidden on the way back down. The wait is C#'s number (`LiftRiderRules`: line x 3600 / capacity, on the
ride time's clock). A wait longer than the ride carries the warning flag (`LIFT_WAIT.Long`), because the lift then limits the skiers it
serves.

Up to `RIDER_LIST_MAX` rider names sit in fixed slots, then one "{N} more riders" slot. A name click selects that citizen
(`selectRider`), and the game's citizen panel opens. The names are the game's Name shape (`RiderRow.name`), rendered by
`LocalizedEntityName` as vanilla's citizen lists do. A level mark sits before each name (`RiderRow.level`), and the slot tooltip names
the level and the board.

A world click on a rider is not offered. The riders move, and a search tree over them would cost about 1.4 ms per tick for 500 riders.

## Foot row and special states

The foot row holds "{N} more riders" and "Follow a skier". The button follows this lift's riders only and is drawn while the lift has
one. C# picks a rider (one on a chair when there is any) and starts the game's follow camera. The row keeps its height without the
button.

- A lift closed for good today (the player's Close, no open trail, a ruin, the night) drops the In line row (`hubRules.liftLineRowOn`).
- A summer tram carries sightseers (`hubRules.liftRidersSightseeing`): it has no Skiing row, and the foot button reads "Follow a rider".
- On a closed lift, walkers already out of their lodge read "Still on the way" (`hubRules.liftStillOnWay`). C# keeps the others inside.
