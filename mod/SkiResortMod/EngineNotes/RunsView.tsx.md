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

## Joins

Live run values join by entity id (`hubRules.runLiveMap`), and lift names join by `LiftRow.entity`. Both joins are memoized, so a live
push re-renders only the rows that moved.
