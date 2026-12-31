# SkiSeasonReportSystem and SeasonReportRules: what a season report knows

## What is stored

The history already holds guests, money and snow for each month of a ski area. It does not say why a month was poor. `SkiSeasonMonth` adds that
part, one row for each month: 240 months on the Welcome Sign and 24 months on the base station of a lift. The hub reads the newest 36 months of the
sign. The resort stars read all of them. A month that fell out of a full record is no good month (`ResortStarRules.Look`).

- **Lift hours:** frames inside the lift hours while the season dates are open. The night runs count when the area has them.
- **No open trail:** the part of the lift hours without an open trail. For a lift it counts the trails at its top station, and only while the
  area has another open trail. A thaw that closes the whole area is not the fault of one lift.
- **Storm:** the part of the lift hours with a storm hold. The area counts the share of its lifts that the storm holds. A lift the player closed never
  counts.
- **Closed or without power:** the part of the lift hours in which the player had closed the lift or it had no power. A storm hold comes before the power.
  The area counts the share of its lifts. An area without a complete lift counts all of them.
- **Closed by the player:** that part of it alone. The findings read the whole number. "Lifts open" on the season page leaves these hours out
  (`SeasonReportRules.InService`): a lift the player closed is no fault. With every lift closed, no hour is left to count.
- **Area hours without an open trail** (`SeasonReportRules.AreaHours`): the share of the closed lifts is closed, and the rest waits for snow.
  Example: 3 of 4 lifts are closed and a fifth of the hours has no trail. The page shows 80 % open and 20 % without a trail.
- **Full billing (lift):** frames billed at the full price, at any hour.
- **Full hours (area), in the same field:** the part of the daylight hours in which the ski area had no room for one more guest. The fifth resort star
  asks for months with few of them (`ResortStarRules.GoodMonth`).
  - At sunset the unlit trails close and only the lit ones count as room. The guests of the day are still there, so an area with night skiing
    is full until 22:00 every winter day. These hours do not count (`DaylightRules.FullWeight`).
  - The month has one number for its lift hours. A full daylight frame thus counts lift hours / daylight hours times. Example: 13 lift hours, 6.5 of
    them in daylight, full for 1.3 hours: 2.6 hours are booked, 20 %.
  - `m_Flags` bits 0 to 2 say what set the room at the last full pass: trails, lodges or lifts. Parking never does: it holds back only guests who drive.
- **Guests by Ski Bus (area):** `m_Flags` bits 8 to 27, up to 1,048,575 a month. `SkiDaySystem` reports them with each area pass (`NoteBusGuests`).
- **Avalanches (area):** `m_Flags` bit 3. An avalanche danger or debris alone kept a trail shut in the lift hours of the month (`SkiHazardSystem.ShutAreas`).
  The trail has snow, a running lift and light after dark, and the player leaves it open (`HazardRules.ShutByAvalanche`). The morning control does not count.
- **Groomed trails (area):** `m_GroomDue` and `m_Groomed`, valid with `m_Flags` bit 4. One look per night of the open season, in the hour from 5:00
  (`SkiOperationsSystem.TryNightEnd`): the trails whose turn it was, and those groomed in full. A load in that hour can count the night twice.
  - No release wrote the two fields before 1.2.0. A test save can have a bus depot's time there: without the bit they mean nothing.
- **Ski area (lift):** the Welcome Sign the lift belonged to. A lift that changes its area starts a second row in that month. The season page of an area
  reads only the rows with its sign. The reference is remapped on load, like `SkiMapLift.m_Lift`, and is empty when the sign was gone at the save.
- **Riders:** everyone who boarded.

A pass runs every 512 frames. It counts the frames since the last pass, two passes at most. A pause counts nothing. A pass with nothing to add
writes nothing, so a lift that is never billed and never ridden gets no buffer.

## Which season the hub shows

`SeasonReportRules.Shown` names the last season from the month after its closing month until the next one opens. Then it names the season that
runs. A city without a month of the last season on record shows the running one. The findings are always about the last season that is over.

## Findings

A finding that could be wrong is not shown. The hub gets three at most: savings first, the largest first, then by cost.

**End earlier, open later.** Months at the end or the start of the dates that lost more than a closed month costs. The worth is that loss, at least
1,000 and 2 % of the costs of the season. All of these must be true:

- "Trails need snow to open" is on. Without it the dates do nothing.
- The season is on record from its first month to its last, each month whole. Otherwise its pass income is not known.
- A closed month after the last month is on record. It is the first one without a guest and without lift hours. An older closed month can be from
  before the resort grew. So the finding comes a month after the season.
- The month has watched lift hours. No open trail, storms and lifts that stood take less than half of them. So late snow or a resort that is still
  being built never reads as "open later". This also covers dates the player changed since: a month that was closed then has no lift hours.
- The month had guests, or nobody rode a lift in it. A month without guests in which lifts carried riders was a month of pass holders.

Pass money is booked in the months of the sale, so it never counts as income of a month. It counts against the finding instead. Fewer months lower the
worth of a pass (`PassSeason.Worth`), so `PassWorthWith` and `SkiPassSeasonRules.Kept` give the share of the pass income that stays. Of all the new
dates the one that saves most counts. A later opening also keeps the snow guns: they run in the month before the opening, whichever that is.

**Lift without an open trail.** Nobody rode it in the month, and its trails were closed in 98 % of the lift hours. It was billed in full for at least
half the month, and it was not closed or without power. At least one of its groomed trails has no snow guns. Otherwise the lever would not help.

**Lift without power.** `SeasonReportRules.NoPower` gives the hub a list of its own, three lifts at most, the longest first. A lift is on it
when it had no power in at least half of the lift hours of a month. It is the part of "closed or without power" that the player had not closed. It has no cost and no
worth, because nothing tells what the lift would have earned.

The lift without an open trail names a cost, not a saving. Snow guns cost money, and the lift is billed as before. It needs a cost of 1,000.

## What is left out, and why

- **Guests for each stop:** the coach takes no people yet. The count would always be 0.
- **Wages as a share of the costs:** true, but no control changes it alone. The cost bar of the season page shows it.
- **A lift the player closed:** it pays a tenth already, and the player chose it.
- **"Close the tram in summer":** only a summer tram pays in full without skiers. Its saving cannot be calculated from the tram alone. With the tram closed, the
  lodges fall from their summer share to a quarter of their winter value (`SkiResortScore.LodgeSeasonOf`). That costs lodge guests, and it lowers
  the attraction the ski area adds to the city. A tram without a summer lodge holds by itself and pays the tenth.
