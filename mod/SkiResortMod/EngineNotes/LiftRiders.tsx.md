# LiftRiders.tsx: the picked lift's riders and buttons

`LiftDetail` is the open part of the picked lift. Its first parts are in LiftCard.tsx. Below the fold with the figures stand the fold
with the riders and the last row. That row is `LiftButtons`, a `CardButtons` of CardRow.tsx: Close lift, Edit, Follow a skier, Delete lift.

## Close lift and Edit

Close lift is a check box, because an on / off feature is a ToggleAct. C# owns the value (`LiftRiderCount.closed`, the saved
SkiLiftService choice). A click sends `!closed`, and C# answers by pushing the value. The tooltip adds the line's fate. When two or more lifts load at the
base station, it also says that the choice closes all of them. Two rows give the upkeep of this lift while it runs and while it is closed
(`LiftRow.costRunning` and `costClosed`). `costMonth` stays the price it pays now. The check box is drawn only for a complete lift with a base station.

Edit sits in the same line, on every picked lift. It opens the lift tool on this lift (`editLift`: the lift-line tile's
entry, whose first step is the section redo), and the camera flies there. It is lit while that tool is on from this Edit, and a click
then closes it (`liftLineToggle`). LiftsView owns the state (`LiftEdit`). A picked lift that C# lists no count for (no base station, or
the riders off) has no check box and no riders.

## Names

Up to `RIDER_LIST_MAX` rider names sit in fixed slots, then one "{N} more riders" slot. A name click selects that citizen
(`selectRider`), and the game's citizen panel opens. The names are the game's Name shape (`RiderRow.name`), rendered by
`LocalizedEntityName` as vanilla's citizen lists do. A level mark sits before each name (`RiderRow.level`), and the slot tooltip names
the level and the board.

A world click on a rider is not offered. The riders move, and a search tree over them would cost about 1.4 ms per tick for 500 riders.

## Follow a skier

The button follows this lift's riders only and is drawn while the lift has one. C# picks a rider (one on a chair when there is any) and
starts the game's follow camera. On a summer tram it reads "Follow a rider".
