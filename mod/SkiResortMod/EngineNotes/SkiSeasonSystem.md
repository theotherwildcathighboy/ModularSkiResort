# SkiSeasonSystem and SeasonWindowRules: the season of each ski area

## Two ways to get the dates

- Automatic: one month before the climate's winter to three months after it (`SnowGunPlumeRules.InOpenSeason`). The climate's
  "SeasonSummer" cuts it. Then it grows month by month at both ends, while the neighboring month is cold on the area's mountain.
- Own: `SkiSeasonDates` on the Welcome Sign, the opening month to the end of the last month. It replaces the automatic dates.

A missing or switched-off `SkiSeasonDates`, a month outside 0 to 11, and a trail without an area all read automatic.

There is no switch between the two. `Edit` gets two months. Months that differ from the automatic ones are saved, both of them. Months equal to the
automatic ones (`SameMonths`) remove the component, or only clear its flag when a later build has put more into it. `AutomaticOf` gives the hub
the map's months at any time.

The two can also become equal without an edit: the player builds trails higher up. `SeasonWindowRules.InForce` then answers with the automatic
dates at once. The next update of the system removes the component (`DropEqual`), not before the heights and the climate are known. From then on
the area follows its trails again. So the months, the tooltip and the saved value never say different things.

While "Trails need snow to open" is off, `InForce` gives the automatic dates to every reader. The months would open and close nothing, but their
longer gun season would still cost money. The saved months stay and count again when the option is on.

## A new month joins after an hour

`Edit` saves the months at once, and the hub shows them at once (`SavedOf`). `WindowOf` keeps the dates from before the first click. The new
ones join when they have been unchanged for one game hour (`EditFrames`). A click on an arrow moves one month, so a player passes months on the way.
Without the wait, a month on the way could end the season. The next staff poll then sent an area without an open trail to half staff and closed
its lodges. The wait is in the season system, so trails, guns, staff and the free season all change in the same moment. In a paused game it does not run. It is
not saved: after a load the saved months are in force at once.

`ResortLive.seasonOwn` and `openSeason` are the dates in force. `seasonOpen` and `seasonClose` are the saved ones.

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
climate's own window. For the automatic dates it is `SnowGunPlumeRules.OpenSeasonKey` inside that window, the number older saves hold. An own
opening after the climate's winter counts for the coming winter: March to October on a December winter. An automatic one counts for it from
June on. `SkiSeasonOpened` holds the key, and so does `SkiOperationsGrace`.

A change to months that open in spring or summer can raise the key when the new months join:

- Staff: the key of `SkiSeasonOpened` no longer matches. With an open trail the next poll writes the new key, so nothing happens. With no open
  trail for 12 hours the area goes off-season, as on the first day of any new season.
- The free season without shed and pump house ends (`SkiOperationsSystem.md`).
- Season passes have their own key (`SkiMoneyRules`), and it does not move. Their worth and the sale months of the default plan follow the
  dates (`PassSeasonOf`, `SkiLiftTicketSystem.md`).

## The snow guns

Own months: from one month before the opening to the last month. Inside the season they pause between two gun seasons of
the climate (April to September on a December winter). There is no pause in a season that opened after the winter, or in one of all year.
The temperature still decides in every hour.

## The end

`IsOver` is true only with own months, on every day outside them. An open trail then closes between midnight and the morning check
(`TrailSnowRules.SeasonEnds`). So the first night after the last month is out of season already. A load, an edit or a new area of the trail
closes nothing by day. A bowl and a 1.0.x run do the same: they keep the hour of their last read (`PassedMorningCheck`). Their state is not saved, so after a load outside the months they read closed at once. A season of
all year is never over. In automatic an open trail stays open while its snow holds.

A night of the groomers leads into the next morning. So they ask for the season of that morning (`NightDate`, `GroomsTonight`): no snowcat
starts on the last evening of the player's months. The exception is a next day in the gun season, as with July to May: then they go out. In
automatic they work on after the season while a piste of the area is open, a new one or a 1.0.x run
(`AddOpenAreas`). An area with only 1.0.x runs always counts as open (`TrailOpen`).

While new months wait to join, `IsOver` needs a date outside both the old months and the new ones. So months made longer at 23:20 on the last
day close nothing at midnight.

`IsOverByMorning` is the same answer for the coming morning. The hub reads it as `seasonOver`: on the last evening it says closed for the season.

## The cache

One `SeasonWindow` per sign, `Entity.Null` for the trails without an area. It is cleared when the trails, their signs, the ground, the climate,
the option or the player's months change. Each answer is then a few compares. The heights of the ground are not up at once
after a load: until then the automatic dates are those without a cold month.
