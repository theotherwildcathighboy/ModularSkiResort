# OverviewPage.tsx: what the first page ranks, compares and leaves out

## Worth a look

`overviewRules.lookRows` makes one list. It takes the problems, the findings of the last ski season, missed grooming and the avalanche danger.
It also takes the worst fault of each other area. Faults stand first, by severity. Then the hints stand by what they cost. The page shows three rows. The rest is one click away.

A row gives a number only when C# sends one. A fault that sets the attraction to 0 gives the attraction that is lost. A lift without riders
gives its upkeep of a month. A finding gives its cost of last season. Every other row says the effect in one sentence.

## The opening guide

`OpeningGuideSystem` says if the city still waits for its first skier. While it does, the steps stay on the page, also when all is built. The end is saved as
bit 1 of `SkiSetting.NoticesClosed` on the city entity, so no new saved type. A save without the bit is judged by its months: ski days, paid tickets or pass
holders. Guests alone are no proof, because a lodge has visitors in summer. An older build ignores the bit.

The first ride comes from `SkiRiderSystem.BoardFrom`, where the day counts a skier. A patroller and a tram's sightseers are no skiers. The hook only sets a
field. The system writes the bit in its own pass, because the first setting of an entity is a structural change. The same pass ends the guide when the months
show skiers but no ride was seen (the visible skiers are off).

The steps read what stands, never how it was built. So they are right for a lift built in one act or piece by piece, and for power from a road or a wire. A
lift that was begun costs what misses of it, of its own type (`overviewRules.liftLeft`). An open lift step names the lift's trouble, so `lookRows` leaves
those rows out. A lift of two types keeps its row. The open steps stand above the done ones. With large text the list takes two pages, and the next step has
to be on the first.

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
