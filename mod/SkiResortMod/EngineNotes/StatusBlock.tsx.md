# StatusBlock.tsx: the status line and the problems band

## Status line

The status line `div.statusRow` has a fixed height of 1.6 em. It holds one text node chosen by `hubRules.statusVariant` (one `<LocText>`
per branch, gate R13), then a hint slot.

While the area has a day to show (`hubRules.todayAvailable`), the status line is a cs2/ui Button. It opens the History view. The
first page of that view is the Today card. The header's History button opens the same view. The button has a chevron at its end and takes the hub's
one selected look (`.buttonOn`) while History shows. A second click returns to the view before. It keeps the same height and the same
tooltip. Without a day to show, the line stays the plain row, and an open card closes.

After the last ride the line reads "Closed for the night", the Today card's own state (`hubRules.areaLifts` over lifts$ and liftRiders$).
The line never says "Open" while no lift runs:

- No lift running, with one closed for the night: "Closed for the night · opens 08:00" (`hubRules.LIFTS_OPEN_MIN`).
- Any other mix with no lift running: "Closed".
- A lift stopped by a problem stays in the band.

When the summer closes the area, the summer says itself in the line, and the hint slot stays empty (`statusHint`).

## Problems band

The problems band `div.problems` is always one `div.problemSlotRow` (1.45 em, `hubRules.BAND_SLOTS`), so its height never changes. It
shows the worst row, the one C# ranks first, and carries the "+N" button that opens the popover with the others. Two or more rows of one
per-lift code fold into one (`hubRules.foldBandRows`). A row is one text node. Clickable rows (`hubRules.problemClick`) are a cs2/ui
Button. Inert rows are a plain div.
