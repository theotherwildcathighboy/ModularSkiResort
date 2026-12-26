# SeasonView.tsx: the season page

One page answers one question: how was the season of this ski area, and what is there to improve? The order is result, picture,
findings, totals, skiing, money. So the findings stand on the first page, also at text scale 1.25 (at least two of them).

- **Way in:** the row "Ski season 2028/29" with its result (`SeasonLink`). It stands under the net in Finances and above the History charts. In summer
  the History page opens with the closed-season note, so the row stands right under that note. The page has no tile of its own.
- **Way out:** any tile, or the row "History" under the chart. The Overview's tile is lit on this page and on History.
- **Head:** the season's name between its arrows, and its net at the right, in the profit or loss color. A player reads this first.
- **Year chart:** the same chart, colors and tooltip as the Finances chart of History, for the twelve months of one season. The bars of the season before
  are gray behind it, and the legend names that season. It has no second net line: two lines that almost touch are hard to read.
  A month still to come shows only a gray bar, and its tooltip names last season's net.
- **Chart height:** `historyRules.yearChartHeight` gives the chart what the first page has left beside the other blocks, 110 to 230 rem. It reads the page's
  room (`hubState.viewRoom$`, written by the view pager) and the text scale, never the drawn rows, so it cannot feed back. The row heights are the ones
  Gameface draws (a row is about 31 rem at text scale 1, the harness draws 28.4).
- **Scale:** `niceMax` with fine steps, so one strong pass month does not press the winter flat more than it must.
- **Totals:** `historyRules.seasonTotals`. Only the three values that compare with the season before. The change compares whole months with the same calendar months of the season before. A season before that
  the area entered partway does not compare. The net shows its change as money, because a percent of a net that crosses zero misleads.
- **Skiing:** the best month, the first and last ski month, and Lifts open. A keep block of its own, so the pager can fill the first page.
- **Lifts open:** the share of the lift hours in which the lifts could run. The tooltip splits the rest: no open trail, storm hold, no power or no
  complete lift. The hours of a lift the player closed are left out (`SeasonReportRules.InService`). The row is missing for a season before the city
  ran with this data, and for one with every lift closed by the player.
- **Findings:** only on the page of the last season that is over. C# works them out (SkiSeasonReportSystem.md). One neutral heading, "What to
  improve": only new dates name a saving. Snow guns and a bus line cost money, so those lines name the change only.
  The cost stands in the value column. Each line has a page name marker, so the forward button says "What to improve" while lines follow.
- **Income and costs:** `RevenueChart`. The two bars share one scale, and the parts add up to 100 % (`sharesPct`, largest remainder).
  The average ticket stands under it.

The layout check (harness/layout-check.js `openView`) opens this page through its row in Finances. It fails when a scenario has a season report
and the page does not open.

The rows are flat, without a wrapper, so the view pager can split the page. The scope switch shows only in a city with two or more ski areas.
The whole city has no findings and no lift hours.
