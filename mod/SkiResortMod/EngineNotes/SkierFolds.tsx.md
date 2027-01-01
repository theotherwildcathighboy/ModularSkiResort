# SkierFolds.tsx: the skiers of the Guests view

## Skiers today

`SkiersNow` covers the shown ski area and reads the day ledger `skiDay`.

- The number of different skiers today.
- A bar for each level with a skier, beside the rating mark of the level (band = level + 1). The longest bar is the level with the most
  skiers.
- The missing line: the level whose skiers most often found no trail of their level from a lift top. C# decides it
  (`SkiResortDayRules.MissingLevel`), and there is none in summer.

`SkierRows` has the tourists, residents and snowboarders among them, in the fold "Tourists and residents".

## Residents who ski

This fold covers the whole city and reads `residentSkiers`. The header holds the residents who ever skied. The rows are this season's
skiers and lesson takers, the residents who moved up a level and the residents who grew up here. The values read "–" until the scan
has run, and the season rows read "–" until a season is known.
