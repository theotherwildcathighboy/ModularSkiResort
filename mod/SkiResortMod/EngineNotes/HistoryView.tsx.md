# HistoryView.tsx: what the History view draws

## Pages and controls

The first page is "Today on the mountain" (TodayCard) while the area has a day to show. The header's History button and the status line
open the view.

The top level shows the chart and the number that matters. The headline is the last whole month against the same month a year earlier.
Tooltips hold the detail. The controls are local values (hubState.ts, nothing is sent to C#): the scope (area or whole city) and the
range. Both charts always draw, and in the area scope the Attraction strip always draws too. Long ranges are grouped by ski season.

## This season so far

Under the charts, "This season so far" (`historyRules.seasonSoFar`) shows guests, ski days, income, costs and net as running totals.
Each total has its change against last season over the same whole months. It also shows the best month, the average ticket, and the income and
cost mix. All of it comes from the history rows, so it needs no C# field. Season snowfall is not repeated here: the Welcome Sign's snow
report card holds it.

## Snow

Snow is not drawn as a line. The Attraction strip's hover names each month's snow at the roll as its two numbers, depth and run
coverage, because snow is never one number.
