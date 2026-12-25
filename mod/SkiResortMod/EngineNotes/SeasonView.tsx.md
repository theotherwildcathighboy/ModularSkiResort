# SeasonView.tsx: the season page

One page answers one question: how was the season of this ski area, and what is there to improve? The order is picture, totals,
findings, income and costs.

- **Way in:** the row "Ski season 2028/29" with its result (`SeasonLink`). It stands under the net in Finances and above the History charts. In summer
  the History page opens with the closed-season note, so the row stands right under that note. The page has no tile of its own.
- **Way out:** any tile, or the History button in the header. The button is lit on this page too and opens History.
- **Year chart:** the same chart, colors and tooltip as the Finances chart of History, for the twelve months of one season. The season before is gray
  behind it.
- **Totals:** `historyRules.seasonTotals`. The change compares whole months with the same calendar months of the season before. A season before that
  the area entered partway does not compare. The net shows its change as money, because a percent of a net that crosses zero misleads.
- **Lifts open:** the share of the lift hours in which the lifts could run. The tooltip splits the rest: no open trail, storm hold, closed by the player
  or without power. The row is missing for a season
  before the city ran with this data.
- **Findings:** only on the page of the last season that is over. C# works them out (SkiSeasonReportSystem.md). One neutral heading, "What to
  improve": only new dates name a saving. Snow guns and a bus line cost money, so those lines name the cost and the change.
- **Income and costs:** `RevenueChart`. The two bars share one scale, and the parts add up to 100 % (`sharesPct`, largest remainder).

The rows are flat, without a wrapper, so the view pager can split the page. The scope switch shows only in a city with two or more ski areas.
The whole city has no findings and no lift hours.
