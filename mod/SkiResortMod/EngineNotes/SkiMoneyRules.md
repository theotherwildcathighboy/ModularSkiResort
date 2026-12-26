# SkiMoneyRules: the money rules (lift charge, tickets, passes, lessons, guest days)

The rules `SkiMoneyRules` implements, by topic. All of it is pure static code. The callers supply the rate numbers.

## Lift charge and billing reductions

- Lift charge: Full = `LiftFixedPerMonth` + `LiftPerKmPerMonth` x km. A lift bills a part of the Full charge in these cases:
  - The lift is not complete (`Unfinished`): `LiftReducedShare`, 25 %.
  - The lift is complete, and its ski area has no counted run (`NoOpenRun`, `LiftAreaRunOpen` false: the area's released score counts 0
    runs): `LiftClosedShare`, 10 %, as a closed building.
  - The lift is complete, the player closed it, and its last rider is off (`ClosedByPlayer`): `LiftClosedShare` too.
  - The lift is complete, its ski area has a counted run, and the lift has had no power for a while (`NoPower`): `LiftReducedShare`.
- The charge bills through `LiftChargeBillingOf`. `LiftOperating(complete, powered)` is the charge's operating count (logs and the hub only).
- A run counts only when its value, the snow open factor included, is > 0 (SkiResortScore.cs:326-338,
  :369-380). So NoOpenRun applies in every period without snow at any backcountry share. With backcountry 0, it also applies to an
  area whose only serving lift is unpowered.
- `LiftOperating` and the charge's Operating count keep the real power. `LiftBilling` is not bound to the UI (no gate-rule R17 entry).
- The caller supplies the rate numbers (`LiftFullRate(lengthM, fixedPerMonth, perKmPerMonth)`, `LiftRate(billing, lengthM,
  fixed, perKm)`). Nothing here reads a `SkiCatalog` row. The one-length overloads are the fixed-grip consts.

## Accrual

The run-upkeep pattern (`SkiRunUpkeepSystem`'s month = TicksPerDay x daysPerYear / 12 sim frames; `TimeSystem.kTicksPerDay`,
Game.Simulation/TimeSystem.cs:18; the ECS systems assert it at arm time): carry += rate x elapsed / month. The whole credits are
debited, and the fraction is carried.

## Ticket gate

The gate checks these states in order:
1. Off (price 0).
2. NoEfficiency (sign efficiency not > 0).
3. NotKnownYet (no score yet, or the area's first score after a load still held).
4. Open on a counted run, else NothingOpen (a running lift alone does not open it).

Gate rule R17 compares `TicketGate`'s
literal values with bindings.ts `TICKET_GATE`.

## Lodge spend

- `LodgeSpendDefault` / `Max` / `Step` alias `SkiCatalog.LodgeSpend`.
- `ClampLodgeSpend`.
- `LodgeSpendFromOldScale(stored)` is only for the one-time Options migration (Mod.MigrateSettings): 0 and the default stay, any other
  value gets +50, at most the slider's maximum.
- `LodgeSpendOf(setting, multiplier)` = floor(setting x multiplier + 0.5) (0 when either is not > 0).
- `SpendPaid(paid, spendPerPerson, moneyAfterTickets)` = min(paid, money / spend) (0 when any is not > 0). The ticket job charges what a
  household has left after its tickets, never into debt.

## Months

`MonthKey` = year x 12 + calendar month 0..11. `MonthOfKey` is 1..12. A month with fewer than `FullMonthShare` (95 %) of its frames
simulated is short (`IsShortMonth`) and booked as partial.

## Guest days

Per ski area and game day, a tourist on leisure at a lodge counts once, but not when its household came by outing that day. An outing
counts only the members not yet counted there that day. The household's day flags are `GuestDayOuting | GuestDayLeisure`. The day key
is `SkiDayRules.DayKey`. The day sets live in the counter.

## Season passes and lessons

- Season passes: `SeasonKeyOf` / `SeasonKeyOfDate` (July on = the year, else year - 1), `PassPrice`, `PassRoll` (the household's one
  deterministic roll), `PassStandingOf` (what its `SkiSeasonPass` says this season), `PassSale` (NotEligible / Declined / Bought /
  CannotPay). The ticket job (Burst) calls them.
- Pass price and pass demand (1.0.2, r3/sliders, DECISIONS 677). The pass is a money price, the Options `SeasonPassPrice`.
  - Range: `PassPriceMin..Max` 20..3,000, step 20. `ClampPassPrice` snaps half up, then clamps.
  - The Options value `PassPriceAuto` 0 (the default) is the automatic price: `AutoPassPrice(SeasonTicket)` = `PassAutoTickets` 6 x the ticket the pass is
    judged against, at most `PassAutoMax` 1,200. `ClampPassSetting` keeps the 0. `PassPriceDefault` 600 is the price at the default ticket. It stands
    in while no ticket is known.
  - `SalePassPrice(setting, ticket)` is what a pass sells at. It is 0 while the ticket price is not > 0 (no pass with tickets off, as in 1.0.1).
  - Demand is judged against the day ticket: `PassFactor(price, ticket)` = clamp01((12 t - p) / (8 t)), with `PassFullAt` 4 and
    `PassSpan` 8. So it is 1 up to 4 x the ticket, 0.5 at 8 x, 0.25 at 10 x and 0 from 12 x. It is exact in long before the one division.
  - `PassRoll(..., factor)` buys with probability share/100 x factor. At factor 1 it is the 3-argument roll bit for bit. So the
    undecided households of an old save roll as before at a price up to 4 tickets.
  - Below 1 the hash also gives a fraction inside its percent: `u = (H % 100 + (H / 100 % 1000) / 1000) / 100`. So the buyers are
    nested. A buyer at a price also buys at every lower one.
  - `PresaleProbability(share, chance, factor)` multiplies p by the factor. Factor >= 1 gives the old p.
  - `PassPriceFromMultiplier(multiplier, ticket)` is only for the one-time Options migration (Mod.MigrateSettings). `PassPrice(multiplier,
    ticket)` and the `PassMultiplier*` constants stay for it and for the old tests.
  - hubRules.ts mirrors `PassFactor` as `passFactor`. test-hub-rules R3S.8 and MoneyBatch T15b use the same table.
- Lessons: `LessonShare` / `LessonMultiplier` consts and clamps, `LessonPrice`, `AreaLessonPrice` (an area's own price, `SnapLessonPrice`, `LessonPriceMax`), `LessonFactor` (lesson demand), `LessonRoll`, `LessonsTaken`, `LessonsPaid`.
  Pre-season pass sale: `PresaleUniform`, `PresaleProbability`, `PresaleDecision`.
