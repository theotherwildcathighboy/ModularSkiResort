# GuestsView.tsx: the months, the skiers of today and four folds

## The months

`GuestsChart.tsx` draws the newest months with guests as bars, at most four (`cardRules.guestMonths`). They are `ResortStarsArea.months`, the last
month of the area's own count, and the month now. That one is lighter with a dashed edge, as in the History view. The gold line is the first star
whose guests in one month the area did not reach yet (`starRules.guestGain`). The next star can wait for something else, so the line can belong to a
later star. When the best month is enough for all stars, there is no line. Bars and line have one scale (`cardRules.monthChart`). A number
stands in its bar when the line crosses the place above it.

The two parts of a bar have the colors of the History view. Green and blue are residents and tourists in every view, and the cyan of a meter is an
amount of one thing. This month and the last one have their parts in `resortLive$`. An older month has them in `history$`
(`historyRules.guestSplit`), so this view subscribes that binding too. C# builds it only while a view shows it. A month that is not on record
there gets a gray bar.

## What keeps guests away

Under the skiers of today (SkierFolds.tsx) stands the state of the ski days (`hubRules.skiDayLine`). A state that stops every skier is a problem
with the yellow triangle, except in the closed season. The other states say how many more skiers there is room for
(`hubRules.skiDayRoomLeft`). Tourist groups that left because of the price are a problem too, with what helps.

## Folds

- Tourists and residents: the people at the lodges, the ones who came for a ski day, and who skis today. Their populations differ by
  design. The notes say what is counted.
- Residents who ski (SkierFolds.tsx).
- Lift tickets.
- Seats and parking: the area's totals, each while the area has a row of its kind. The people inside over the seats of the active own
  lodges (lodgeSeats$), and the spaces, each counted once (lodgeParking$). The numbers of one lodge are on its card in the Buildings view.
