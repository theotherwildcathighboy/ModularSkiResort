# GuestsView.tsx: bars, folds and the area totals

## Bars

The arrivals of this month and last month are two bars on one scale (`hubRules.guestBarScale`, integer flex-grow through
`guestBarParts`).

## Folds

The table is three Folds: Lodges, Sent and Tickets. Their populations differ by design.
The notes say what is counted and what tickets do.

## Area totals

The per-lodge seat and car space rows are in each lodge's fold of the Buildings view. Under the folds, this view keeps only the area's
totals:

- "Lodge seats": the people inside over the seats of the active own lodges (lodgeSeats$).
- "Car spaces": the area's spaces, each counted once (lodgeParking$).

Each line shows while the area has a row of its kind.
