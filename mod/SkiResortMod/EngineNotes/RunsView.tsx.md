# RunsView.tsx: the card of the picked trail, the notes above the list and the joins

## The card and the planner

A click on the row of a trail picks it, and its card (`RunPropRows`) opens under the row (CardRow.tsx). A pick from the map or from another page
opens the group of the trail first. The card stays while the trail tool is on for its Edit, and while the planner is open.

Above the list stand only the rows of the Resort Planner (Quick runs). Its plan sheet holds the proposed lifts and their build state. The sheet
stays there while the planner is closed and the sheet has rows.

## Snow visuals note

While the game's Snow visuals option is off (`CityStats.snowVisualsOff`), one note sits above the list. The runs then draw almost no
snow, and without the note the player could not tell that they still work.

## The season fold

`SeasonDates` is one line above the list for every ski area with a sign: the opening month and the last month between arrows. It shows the saved
months, or the map's own. The clicked months stay on the line until C# answers with the same two, or for three seconds. It is not drawn while snow gating is off, because the months do nothing then.
The list below is what the months open and close, so the control is here and not in Finances. It is keyed by the sign, so clicked months that
C# has not answered yet never show on another area.

## Joins

Live run values join by entity id (`hubRules.runLiveMap`), and lift names join by `LiftRow.entity`. Both joins are memoized, so a live
push re-renders only the rows that moved.
