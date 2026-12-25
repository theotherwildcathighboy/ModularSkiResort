# SkiSeasonReportSystem and SeasonReportRules: what a season report knows

## What is stored

The history already holds guests, money and snow for each month of a ski area. It does not say why a month was poor. `SkiSeasonMonth` adds that
part, one row for each month: 36 months on the Welcome Sign and 24 months on the base station of a lift.

- **Lift hours:** frames inside the lift hours while the season dates are open. The night runs count when the area has them.
- **No open trail:** the part of the lift hours without an open trail. For a lift it counts the trails at its top station, and only while the
  area has another open trail. A thaw that closes the whole area is not the fault of one lift.
- **Storm:** the part of the lift hours with a storm hold. The area counts the share of its lifts that the storm holds.
- **Full billing (lift):** frames billed at the full price, at any hour.
- **Depot (area):** frames in which a bus depot stood and no bus line served a lodge.
- **Riders:** everyone who boarded.

A pass runs every 512 frames. It counts the frames since the last pass, two passes at most. A pause counts nothing. A pass with nothing to add
writes nothing, so a lift that is never billed and never ridden gets no buffer.

## Which season the hub shows

`SeasonReportRules.Shown` names the last season from the month after its closing month until the next one opens. Then it names the season that
runs. A city without a month of the last season on record shows the running one. The findings are always about the last season that is over.

## Findings

A finding must be true, have a lever and be worth money. It is worth at least 1,000 and at least 2 % of the costs of the season. The hub gets
three at most, the largest first.

- **End earlier, open later:** months at the end or the start of the dates that lost more than a closed month costs. The newest month on record
  outside the dates and without a guest is that closed month. The worth is the loss of those months above that cost. One unknown month ends the run,
  and a month that pays for itself stays. Dates over the turn of the season and dates of all year get no such finding.
- **Lift without an open trail:** nobody rode it in the month, and its trails were closed in 90 % of the lift hours. It was billed in full for at
  least half the month. One of its groomed trails must have no snow guns, or the lever would not help.
- **Depot without a line:** its upkeep in the months without a bus line to a lodge. It goes away once a line serves a lodge.

## What is left out, and why

- **Guests for each depot:** guests start at home, not at a depot. The count would always be 0.
- **Wages as a share of the costs:** true, but no control changes it alone. The cost bar of the season page shows it.
- **A lift the player closed:** the close does not lower its bill, so the finding would have no lever.
