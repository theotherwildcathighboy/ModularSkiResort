# OverviewPage.tsx: what the first page ranks, compares and leaves out

## Worth a look

`overviewRules.lookRows` makes one list. It takes the problems, the findings of the last ski season, missed grooming and the avalanche danger.
It also takes the worst fault of each other area. Faults stand first, by severity. Then the hints stand by what they cost. The page shows three rows. The rest is one click away.

A row gives a number only when C# sends one. A fault that sets the attraction to 0 gives the attraction that is lost. A lift without riders
gives its upkeep of a month. A finding gives its cost of last season. Every other row says the effect in one sentence.

## Hidden hints

A fault has no hide button. A hint has one. C# keeps the entry in the hidden setting `HiddenHubHints`, not in the save
(`HiddenHintRules.cs`). The entry holds the place of the Welcome Sign, the id of the hint and the month in which the next ski season opens. From that month on
the hint shows again. The ids are in `overviewRules.hintId`. An id is a part of the player's settings: do not change what an id means.

## The month

The left column is `resortLive`, the numbers of Finances and Guests. The right column is the last month of `history`. An area without a
stored month has "First month" as the heading and an empty column, never zeros. In the off-season, income and costs replace guests and net.

## The chart

The chart starts at the first month of the ski calendar, so bit i of `passSaleMask` is slot i. The gray bars are the same months of the season before.

`history` and `seasonReport` have no Demand flag. C# writes them only while the page is on screen, and at most once per `Tuning.HistoryProgressPushS` for
the month in progress.
