# RunsView.tsx: the context area, the notes above the list and the joins

## Context area

The context area holds the Resort Planner's (Quick runs) rows or the picked run's rows, and it is empty when idle. The prop rows
(`RunPropRows`) act on the focused run. A click on the row of a run picks it. While the trail tool is on for the picked trail's Edit, the
area keeps that trail's rows.

The plan sheet of the Resort Planner holds its proposed lifts and their build state. It stays at the top while the planner is closed
and the sheet has rows.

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
