# SkiLiftTicketSystem.Presale: how the pre-season pass sale pools households and why a sale tick drains no arrivals

The pre-season pass sale is the ticket system's second job. It runs once per (ski area, season key). It starts at the first ticket
tick of the first month on sale (August for the map's own season and a December winter). The gate does not need to be open.
A household buys for the coming season. So the sale rates the area as if fully open (`SkiResortAttractivenessSystem.ComputePresale`:
snow gating off, every installed lodge and the school active, efficiency 1). It pools by every lodge that passes, or that would
pass if it were active. A lodge closed when the snapshot was taken is not in the ski days lodge list. It comes from
`SkiResortAttractivenessSystem.CopyInactiveLodgeInfo` (road, not destroyed, no slope-side test). A lodge closed later comes from
`ClaimJob.LodgePresale`. The 1.0.2 release test showed why. At the first open-gate tick, the lodges closed for the off-season were
still shut. The area had no target, and the season was marked done with no sale. The bridge check of d9eae884 then found that the
closed lodges were missing from the lodge list. One Burst job rates every resident
household of the area's pool and sells passes in bulk. The first-arrival sale (SkiLiftTicketSystem.cs, see SkiLiftTicketSystem.md,
"Season passes") then applies only to households that were not in the pool. These are new residents, or households out of reach when the sale ran.

## The pool

SkiDaySystem keeps no household-level pool (an area snapshot plus a citizen walk). So this job reuses the snapshot through
`SkiDaySystem.TryCopyPresaleInputs` and the same SkiDayRules functions (WithinReach, ClassOf, Chance). The inputs are the as-if-open attraction and school
factor, price tolerance, class confidences, knobs and xz of the target lodges. It walks resident households itself (own query:
Household + PropertyRenter + HouseholdCitizen, not tourist, commuter, homeless or moving away). Pool = such a household with no
SkiSeasonPass standing this season (`SkiMoneyRules.PassStandingOf`) whose home is within ski-day reach of a target lodge of this
area.

Per pool household, the job computes:
- d = straight line home to nearest target lodge.
- class = ClassOf(d, adult, owns a vehicle).
- Chance(resident, attraction, d, openShare 1, powder 0, ticket price now, tolerance, school factor, confidence, knobs, pass holder).
- p = `SkiMoneyRules.PresaleProbability(PassShare, chance, PassFactor)` (1.0.2: the pass demand factor, set once per schedule from
  `PassFactor(pass price, ticket now)`).
- One deterministic roll (`SkiMoneyRules.PresaleUniform`: household index + season key. It differs from the first-arrival roll).

A buyer pays `SalePassPrice(SeasonPassPrice, ticket now)` if its money covers it (never below 0, else CannotPay). The job books the payment exactly
like tickets (a FeeEvent per pass). Every pool household gets a standing: Bought, or Declined (rolled out and could not pay both store
Declined).

### Per-area sale (1.0.4)

Each area sells at its own plan: `AreaPrice.SalePrice`, phase and window position (`SkiPassPlanRules`). An area with no sale this hour
(SalePrice 0) is skipped. `m_SaleApplied[sign]` holds the window position of the last applied run per area, and a NoTarget area
still sets it. `CopyAllTargets(hour)` caches every area's target lodges once per game hour. A household is asked by the NEAREST
area that sells now (`SkiPassRules.AskedHere`). An area without a sale, or a sold-out one, leaves it to the next selling area in reach.
A yes stands wherever it was given. A no stands only at the nearest area (`NoStands`), so that area can still ask later.
With one area both rules are always true. Each bought pass writes SkiSeasonPassArea: the selling sign, and `PoolFlags` (AreaFlagPool and AreaFlagPriced) when
the area is on the default plan. Exception: another area is sold out and as near or nearer. Then the flags are 0 and the pass is good only at the seller
(`OtherAreas.PassFlags`). A pool pass would be good at the full area too, past its limit. The first-arrival sale (TicketJob) reads
the same lodges from the household's home (`SkiPassRules.ArrivalView`). It asks each area whether it is sold out at that moment, not at
the start of the hour (`CopyArrivalTargets`). So `PassFlags` and `NoStands` hold there too. A household that said no to a pass which would not be
good at the area it now skis at is asked once more there (`SkiPassPlanRules.AsksOnceMore`, `PassFlagAskedTwice`). It is also asked once
more where the pass costs so much less than the one it declined that it is not the same pass (`CheaperHere`). Example: area A has its own dear plan, area B the default one. Two
areas on the default plan with about the same price sell the same pass, so one no counts for both. Demand is `SkiPassPlanRules.Demand(price, SeasonTicket, value left)`.

### Limit (1.2)

An area sells at most `SkiPassRules.PassLimit(room, LimitDemand)` passes a season. Room = `SkiDayRules.FullDayRoom`: the least of the runs'
capacity (`PresaleResult.RunsCapacity`), the installed lodges' day capacity and what the lifts carry. A closed lift
counts too, until the player kept it closed for a whole lift day (`SkiLiftChargeSystem.IsClosedForDay`). With every lift closed that long the room is 0,
and nothing is for sale. A side the area does
not have is left out, so a tram without trails has the room of its lodges and cabins. No powder, no parking.
- **LimitDemand** = `PassFactor(early price, BestTicket x worth of the season)`, for a full season. The factor keeps the price a choice: with a fixed limit, a
  full hill earns most at the end of the slider. With this one it earns most at 6 x the ticket.
- **It holds all through a sale.** The early price is locked, and `BestTicket` moves only when the area is built. New season months can move the limit too. A rise, a ticket cut or a
  shorter winter puts off buyers (`Demand`). They do not lower the limit under what is sold, so no sale stops with room free.
- **A limit of 0:** `PassLimitOf` names what sets it only while the room is 0. With room free the price alone leaves no buyer, and it names nothing.
- **The hub** shows what sets the room (`RoomBy`), because only that can raise the limit while the price is locked.
- **Count.** Every run counts the households that hold a pass of this area for this season, from the saved `SkiSeasonPass` and
  `SkiSeasonPassArea`, before the buy-hour test. So nothing new is saved and a reload in the middle of a sale changes nothing.
  `m_PassHeld` keeps the last count in memory for the first-arrival sale and the hub.
- **Trim.** SaleCollectJob drops the buyers beyond the limit in the order of the household index. They pay nothing and get NO standing,
  so they pay day tickets and are asked again next hour. They buy when the limit rises.
- **Passes above the limit** (sold by an older version, or before a lodge was removed) stay good to the end of the season.
- After a load, an area whose sale months are over has no count of its passes, so it reads as not sold out (accepted).
- An area without a lodge that takes arrivals has no room to read and no limit (it sells nothing in the pool either).

## Ordering

The job writes household money and PlayerMoney like TicketJob. The main thread applies its standings as components at the next tick's
step 1 (batch structural change). So a tick that starts a sale does not drain arrivals (they stay in the counter's pending list, and
nothing is lost or repeated). A ticket job in the same window could not see the standings and would sell the same household a pass again.
The system schedules a sale only with no ticket job in flight (right after step 1).

## Cost and logs

One job per ski area per season, O(resident households) in Burst over a chunk list. The system times the main-thread schedule and apply,
and writes them once in the `Passes [season sale]` line. Unverified in game.

r240: every hourly run walks every resident household of the city. It tests the buy-hour hash first. Then it rates the households whose
hour has come and that have no standing. So the cost scales with the city, and the first run after an install late in the window rates
most of them. The sale is now an IJobChunk with ScheduleParallel: one total per chunk, the rows through a NativeQueue. Then one small
IJob sums the totals in chunk order and lists the rows by household index. Each household is decided by its own index and hashes,
so the split changes no decision. With Options > Diagnostics, the first run of a load completes the vanilla jobs it reads. Then it
completes the sale at once. Both are timed (`Passes [sale] job` line). Without the option nothing waits. SystemBase completes the job
at the next update (16 frames later) in BeforeOnUpdate, outside the perf meter.

Logs: `Passes [season sale]` once per area per season (also says when an area had no target lodge), ARMED clause (PassArmedText), DUMP.
Known limits:
- A load mid-season runs the check again, but only households with no standing are pooled, so nothing is sold twice.
- A save made between the sale job and the next tick's step 1 loses the standings, and those households are decided again.
