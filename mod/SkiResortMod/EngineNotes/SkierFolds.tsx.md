# SkierFolds.tsx: the rows of the two skier folds

GuestsView mounts the two folds after "Ski-day trips" and before "Lift tickets", so the view reads arrivals, trips, on the trails,
tickets.

## Skiers today

This fold covers the shown ski area and reads the day ledger `skiDay`.

- The header holds the number of different skiers today.
- A level bar follows. It uses integer flex parts, the same segments as the Mountain difficulty bar.
- A legend of four equal cells follows: the rating mark of the level (band = level + 1) and the count.
- Then the rows Snowboarders, Residents and Tourists.
- Last, a fixed-height slot for the missing line: the level whose skiers most often found no trail of their level from a lift top. C#
  decides it (`SkiResortDayRules.MissingLevel`), and there is none in summer. The slot keeps its height when empty.

## Residents who ski

This fold covers the whole city and reads `residentSkiers`. The header holds the residents who ever skied. The rows are this season's
skiers and lesson takers, the residents who moved up a level and the residents who grew up here. The values read "–" until the scan
has run, and the season rows read "–" until a season is known.
