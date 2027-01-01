# LiftCard.tsx: the open part of a picked lift

## Order

1. `LiftState`: why the lift takes nobody. A problem has the triangle and its full sentence. The hours of a closed lift have the clock.
2. `LiftPicture`: where the skiers are. They ride up, ski down, come back and stand in line. All four numbers are C#'s (`LiftRiderCount`).
3. `LiftTimesBars`: the wait beside the ride on one scale (`cardRules.liftTimes`).
4. The line of the next star, when one more lift helps it.
5. The fold "All figures" (`LiftFigures`), then the riders by name and the buttons (LiftRiders.tsx).

The picture is hidden while the lift is closed and nobody is left on it (`liftPictureShown`).

## The states of the picture

- No trail at the top: the way down is a dashed yellow line with the triangle, and the bars are gone. Nobody waits for such a lift.
- A lift closed for good today (the player's Close, no open trail, a ruin, the night) has no line (`hubRules.liftLineRowOn`).
- A summer tram carries sightseers (`hubRules.liftRidersSightseeing`): it has no way down and no skiers.
- On a closed lift, walkers already out of their lodge read "Still on the way" (`hubRules.liftStillOnWay`). C# keeps the others inside.

## The wait

In line counts the skiers who stand in line, plus the held skiers. The wait is the line divided by the capacity, in minutes at 1x speed,
as the ride is. Both bars end at 10 minutes, or at the longer of the two times. C# decides that a wait is too long (`LIFT_WAIT.Long`): it
is longer than the ride, because the lift then limits the skiers it serves. The bar gets yellow stripes, and the sentence below says so.

An SVG attribute reads no variable. So the colors are copies of the tokens (`cardRules.PIC_COLOR`), and test-hub-rules compares them.
