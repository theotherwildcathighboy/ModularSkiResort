# TodayCard.tsx: what "Today on the mountain" shows and where it mounts

## Where it mounts

The status line is the day's state at a glance. A click on it opens the History view, whose first page is this card, and the header's
History button opens the same view. HistoryView mounts the card first, then a page break (`styles.pageBreak`), inside the paged view
slot. So the pager keeps "never a scrollbar" at every window size.

## Rows

The rows are `InfoLine`s with their values in the value column:

- Lifts, then the clock row (Last ride or Lifts open, `hubRules.todayClock`).
- New snow, Groomed last night, Skiers today, Lift rides.
- Vertical skied, in feet or meters: the lifts' rise per ride.
- Lessons, while the area has a ski school.
- Lunches, while the area has a lodge and the Lunch break is on in Options. Its tip names the busiest lodge by its Lodge seats row.
- Busiest lift and Longest line.
- Avalanche danger, while the Mountain hazards switch is on: the word and its cause ("Considerable: new snow"). Low has no cause. A dash
  while there is no word: before the first pass, or no trail here can slide.
- The EVENTS lead and at most three events, newest first, with the count of the rest.

The season and what the resort has decide the rows, never the day's count. A row that comes and goes moves the rows below it.

In summer one note replaces the day rows. The events stay. New snow does not show. The summer card has no page break after it.
It is three rows, so the charts of History follow on its page. Else the page would stay almost empty.

## Data and what is left out

The card reads the day ledger `skiDay` (kept in memory only), the lift rows (status, `lastRideMin`), the riders' Close lift flag and the
snow report.

Some numbers are left out on purpose. The status line above the card shows the open trails and the snow pair. The Guests view shows
the guests of this month.
