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
- Lessons, only while the area sold lessons this month or last month.
- Lunches, once a lunch was served today or yesterday. Its tip names the busiest lodge by its Lodge seats row.
- Busiest lift and Longest line.
- The EVENTS lead and at most three events, newest first, with the count of the rest.

In summer one note replaces the day rows. The events stay, and New snow shows only above 0. The summer card has no page break after it.
It is three rows, so the charts of History follow on its page. Else the page would stay almost empty.

## Data and what is left out

The card reads the day ledger `skiDay` (kept in memory only), the lift rows (status, `lastRideMin`), the riders' Close lift flag and the
snow report.

Some numbers are left out on purpose. The status line above the card shows the open trails and the snow pair. The Guests view shows
the guests of this month.
