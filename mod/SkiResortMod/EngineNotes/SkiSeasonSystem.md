# SkiSeasonSystem and SeasonWindowRules: the season of each ski area

## Two ways to get the dates

- Automatic: one month before the climate's winter to three months after it (`SnowGunPlumeRules.InOpenSeason`). The climate's
  "SeasonSummer" cuts it. Then it grows month by month at both ends, while the neighboring month is cold on the area's mountain.
- Own: `SkiSeasonDates` on the Welcome Sign, the opening month to the end of the last month. It replaces the automatic dates.

A missing or switched-off `SkiSeasonDates`, a month outside 0 to 11, and a trail without an area all read automatic.

## Why the gate exists

Without dates, thin October snow opened a trail at the morning check and closed it the same day. The dates keep a normal map as it was.
On a cold mountain the snow of that month does not thaw, so the reason for the gate is gone there.

## The cold month

A month is cold when its mean air is 5 C or more below freezing at the mean height of the area's trails.

- The curve is `ClimatePrefab.m_Temperature`, averaged per calendar month (24 samples), without the game's override. The lapse rate and
  the base height are the game's own (`SnowLineSystem`), 1 C per 100 m.
- In the vanilla climates the warmest hour of a month is 4.4 C above its mean (median), 7.2 C at the 90th percentile.
- Hours above freezing in a month of 24: 5.3 at a mean of -3 C, 3.1 at -4 C, 1.7 at -5 C. At -6 C: 0.9.
- So at -5 C the snow of the month stays.
- With a drop of 1,000 m, the low end of the trails is about 5 C warmer than the mean height. Its month still averages at freezing.
- The height is the mean ground height of the trails, weighted by surface. The summit alone would open an area whose slopes are green. The
  base alone would keep a glacier closed because of its lowest trail. Cat tracks are roads and do not count.

The month before the season joins from this height above the base (October, or April with a June winter):

| Climate | Height |
|---|---|
| Tampere | 390 m |
| Lakeland | 570 m |
| Great Highlands | 1,020 m |
| Windy Fjords | 1,030 m |
| Twin Mountain | 1,200 m |
| Mountain Village | 1,570 m |

SW-9 in tests/ResortBatch prints it for the recorded curves.

## The key

`SeasonWindowRules.Key` numbers the season of an area. It steps on the day the area's season opens. Its anchor is the start of the
climate's own window, so inside that window it is `SnowGunPlumeRules.OpenSeasonKey`, the number older saves hold. An opening after the
last day of that window (June on a December winter) counts for the coming winter. `SkiSeasonOpened` and `SkiOperationsGrace` hold it.

## The end

`IsOver` is true only with own months, from the first morning check after the last month (or after the player's edit). `TrailSnowRules.GatedState`
and `RunSnowRules.SeasonGate` then close an open trail. In automatic an open trail stays open while its snow holds.

## The cache

One `SeasonWindow` per sign, `Entity.Null` for the trails without an area. It is cleared when the trails, their signs, the ground, the climate,
the days per year or the player's months change. Each answer is then a few compares. The heights of the ground are not up at once
after a load: until then the automatic dates are those without a cold month.
