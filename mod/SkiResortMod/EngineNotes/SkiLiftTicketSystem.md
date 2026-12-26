# SkiLiftTicketSystem: how lift tickets, passes, lessons and lodge spend are charged and booked

Each arriving guest (`SkiGuestCounterSystem.DrainArrivals`) pays the ticket price from their household into the city's balance when
the gate is open (`SkiMoneyRules.TicketGateOf`) and the household can pay. Never into debt: `SkiMoneyRules.TicketsPaid = min(people, money / price)`.
The system admits the rest free and counts them as unpaid. Low money makes residents move away (HouseholdBehaviorSystem.cs:172), and
hotel tourists leave (TouristLeaveSystem.cs:60-73).

## Money movement

It follows the vanilla transit fare (ResidentAISystem.BoardingJob : IJob, ResidentAISystem.cs:3393). The fare at :3922-3935 has three
parts:

- `EconomyUtils.AddResources(Resource.Money, -price, household resources)`
- `PlayerMoney.Add` on the City entity
- a `ServiceFeeSystem.FeeEvent{m_Amount 1, m_Cost price, SkiLiftTicketSystem.FeeLine = PlayerResource.Leisure since 1.1 (was PublicTransport), m_Outside false}` on the fee queue

One Burst IJob runs per tick that has arrivals (EconomyUtils.cs:307-338, PlayerMoney.cs:33-36). Money moves. None is created or lost. A
City without PlayerMoney charges nobody: guests go free, with one WARN per load.

## Booked as Park Fees (the vanilla Leisure fee line)

Since 1.1 the line is `PlayerResource.Leisure` ("Park Fees" in the Budget, OPPORTUNITIES #2). Old income stays in the public transport history, so a year chart splits across two lines (R13). Whether the Parks and Recreation budget collects the line is checked in game at the wave merge (B1 report, bridge test). This is always on (the Options switch and the direct-add path were removed 2026-11-05, DECISIONS 607). Each paid lift ticket, season pass,
lesson and lodge spend enqueues one FeeEvent like the bus fare, so the income shows in the Economy panel. The job does NOT add the total
to PlayerMoney. BudgetApplySystem.cs:28-60 credits the fee line (CityServiceBudgetSystem.cs:225-226) into PlayerMoney itself. So adding
it here too would pay the city twice. The system handles the fee queue and its dependency as ResidentAISystem does (:265, :277, :285,
ServiceFeeSystem.cs:443-452). The jobs read PlayerMoney only to check that the City has it (no PlayerMoney: guests booked free).

Unverified in game:

- that the Economy panel line rises and the treasury is credited once
- that fee income reaches the treasury at all, with Realistic Workplaces And Households ("RWH") loaded (one WARN per load). RWH replaces
  BudgetApplySystem with its own copy.

## The gate

The first match wins:

1. Off (price 0)
2. NoEfficiency (the sign's efficiency is not > 0)
3. NotKnownYet (no score yet, or the area's first score after a load is still held: `AreaScoreView.WriteHeld`)
4. Open on a counted run (RunsCounted), else NothingOpen.

A running lift alone does not open the gate. Free entry during a load hold is accepted (at most RatingHoldMaxTicks = 1,024 ticks). The
inputs per ski area with arrivals ("slot") are the hub's source and rule (SkiResortStatsSystem's ticket gate). The system computes
efficiency IN THE JOB from a `BufferLookup<Efficiency>` (the BuildingUtils.cs:121-133 formula). So the main thread never waits on the many
jobs that write Efficiency. The code does not call `BuildingUtils.GetEfficiency(DynamicBuffer)`, because its overload set includes
GetEfficiency(Span<float>): CS7069 on net48.

## Step order per tick

Try/catch around all of it.

1. Complete last tick's job and book its results into the ledger.
   - 1b: apply last tick's pre-season sale.
2. Read the settings live.
   - 2b: the gate watch.
   - 2c: start a pre-season sale.
3. Drain the counter's arrivals (none -> return).
4. Price 0 -> every arrival is booked free (no job).
5. One slot per distinct sign.
6. Fill the persistent lists and schedule TicketJob on Dependency.

The lookups (Efficiency RO, Resources RW, PlayerMoney RW) make ECS order the job after every writer of household money or PlayerMoney.
They also make ECS order every later writer after the job.

## Phase, cadence and cost

The system runs in GameSimulation, anchored `UpdateAfter<SkiLiftTicketSystem, SkiGuestCounterSystem>` (Mod.cs). The anchor is not
load-bearing: the counter's pending list is DRAINED, so a different offset neither loses nor repeats an arrival. Pause stops the system.
The Editor never arms it. Cadence: GetUpdateInterval 16 (the counter's interval).

Cost: `Tickets [cost]` after Tuning.CostTicks ticks with arrivals.

- The system re-arms once per game day at the first tick at or after 12:00 (SkiDayRules.DayKey), behind Options > Diagnostics.
- It does not measure a busy arming tick.
- It writes a midday measurement partial if the measurement is not finished when the game day ends.

There is no synchronous part: nothing here waits on the job. The load-time measurement never writes when no guest arrives after a load.

## Gate watch

Step 2b runs every tick, whether or not guests arrive. When the attraction Generation, the lift-charge Revision or the price moved, the watch computes one gate per live sign. It uses `SkiMoneyRules.TicketGateOf` with exactly the hub's inputs (SkiResortStatsSystem, the `live.TicketGate` line). A changed gate (or a new sign) writes one `Tickets [gate]` line through m_GateLog. The LogWindow is 10 s, because a counted run can flip with the snow. The watch silently drops a sign that left, and prunes it from the charged gates too. Releasing the first-write
hold moves the attraction Generation, so the watch leaves NotKnownYet on that pass. The system records the job's charged gate per sign
(DUMP "gates (charged)"). It counts each disagreement with the watch and does not log it.

## Contract (house pattern)

- A "created" line.
- A per-load reset in OnGameLoadingComplete.
- OnGamePreload completes the job and books its results first (money already moved must reach the ledger before it resets). Then it
  flushes the gate fold (try/caught: GameSystemBase.cs:85-96).
- The guest counter's OnGamePreload runs first. It books that job through BookInFlightForPreload before it writes the `(until the load)`
  month lines.
- OnDestroy completes and disposes.

## Lodge spend

Lodge spend is optional. The setting is Options -> Balance, 0-200, default 80, 0 = off. The system reads it live
(`SkiMoneyRules.ClampLodgeSpend`).

- Per request, on the main thread: SpendPerPerson = `SkiMoneyRules.LodgeSpendOf(setting, the lodge row's SpendMultiplier)` when the
  arrival's building is a lodge (the prefab catalog's LodgeDefs view), else 0. It is a plain int, so the Burst job reads no catalog row.
- In the job: only for a PAYING guest of an OPEN gate (or a pass holder), AFTER the ticket and the lesson. The job uses
  `SkiMoneyRules.SpendPaid(paid, spend per person, money left)`. It never goes into debt. It books the spend like the ticket (Book) and
  records it with AddLodgeSpend.

Price 0 = gate Off = nothing charged. Setting 0 = no change at all.

## Season passes

The job decides ONCE per season for a RESIDENT household (request.Tourist == 0) at an OPEN gate with no standing for this season. It decides at the household's first such arrival. No standing means SkiSeasonPass is absent or of an older season (`SkiMoneyRules.PassStandingOf`). The exception: the job skips the decision
when the pre-season sale decided it already. The decision is `SkiMoneyRules.PassSale(share, household index, season key,
pass price, household money, pass factor)`. The pass price is `SkiMoneyRules.SalePassPrice(SeasonPassPrice, the lift ticket now)` and
the factor `PassFactor(pass price, the lift ticket now)` (1.0.2: fewer buy above 4 x the ticket). The outcomes are:

- Bought -> the job takes the price from the household (never below 0). The arrival's people ski free (ledger PassHolders). The job books
  it like tickets (Book). FeeBookedThisLoad = tickets + passes + lessons + lodge spend.
- Declined / CannotPay -> lift tickets as before and a Declined standing (not asked again this season). With two areas see SkiLiftTicketSystem.Presale.md, Per-area sale.
- Share 0 / a tourist = nothing written.

A holder pays 0 at the gate for the season and still takes lessons and spends at the lodge.

The job only READS the component (ComponentLookup) and appends PassWrite rows. ApplyResults (step 1 of the next tick, main thread) adds
or overwrites SkiSeasonPass. So no structural change happens in the job. A Temp map inside the job remembers a household that arrives
twice in one batch. Known limit: a save made between a purchase (job) and the next tick's step 1 (<= 16 frames) loses the component. The
household then rolls the same way again and pays twice.

Pre-season pass sale: `SkiLiftTicketSystem.Presale.cs` (its header says how the pool is built and why a sale tick does not drain
arrivals). Step 1b applies it. Step 2c starts it. It feeds the same pass totals.

### Sale window and destination pass (1.0.3, R3-B, `SkiPassRules.cs`)

Nothing new is saved: every decision is a hash
of (household, season) or a standing that 1.0.2 already writes.

- **Sale window.** Season months 1-2 sell at the setting. Months 3-4 sell at `SteppedPrice` (+15 %, snapped to 20). From month 5
  nothing sells (`SkiPassRules.PhaseOf(SeasonPosition(normalizedDate, SeasonFirstMonth))`). Before 1.0.3 the sale ran once in month 1
  and first arrivals bought all season.
- **Hourly sale.** Step 2c starts the pool sale once per ski area per game hour (`SaleHourKey`) while the window is open. A household
  is in a run's pool only once its own buy hour has come (`HourCome(index, season, windowPos)`). The buy hour is
  `BuyPosition = 1 - sqrt(1 - u)`: 43.75 % of the households in month 1, 75 % before the step. Each run writes Bought or Declined,
  so a household is rolled once. `m_SaleAppliedPos` is the window position of the last applied run. The log folds the runs into one
  `Passes [sale]` line a game day.
- **First arrivals** buy only inside the window, at the window's price (`TicketParams.SalePrice`). They buy only when their buy hour
  has come by `m_SaleAppliedPos`. Else the household waits for its pool run and pays the ticket today.
- **Destination pass.** A tourist party rolls once a season (`DestRoll`, salt DEST) against `DestShare`. `DestShare` is share x
  `PassFactor(pass, ticket)` x `PriceFactor(fee, the area's tolerance)`. One on a pass pays `DestFee = min(80 % of the ticket, round(pass / 4))`
  per person instead of the ticket, never into debt (`TicketsPaid`). Then it pays lessons and lodge spend as a paying guest. The fee
  books with `ledger.AddPasses(sign, 0, fee money, payers)`: pass income and guests on a pass, no season-sale fields.
  `TicketSlot.DestShare` / `DestFee` come from the main thread (BuildSlots, `DestShareAt` reads `SkiDaySystem.PriceToleranceOf`).
  The send gives such a party P = 1 (SkiDaySystem ClaimJob `DestPassAt`, the same roll). Logs: `Passes [destination] first`, then
  folded lines, and DUMP totals.

## Per-area prices (1.0.4, `SkiLiftTicketSystem.Prices.cs`, `SkiPassPlanRules.cs`)

Each ski area (Welcome Sign) has its own day ticket and its own season pass plan. The plan has 4 parts:
- the early price (20-3,000, step 20).
- the rise per step (0-50 %, step 5).
- the season months on sale (one unbroken run, bits 0..11, 0 = July on a December winter).
- the months a rise starts (inside the run, never on its first month, at most 3).
Prices rise compound, and each rise snaps to 20 (`PriceAfter`). A rise ends at 2,000 (`PassRiseTop`), as before the slider went to 3,000. So a sale in progress and an old plan keep their prices. An early price above 2,000 does not rise.

**Persisted state:**
- On the sign: `SkiPassPlan` (36 bytes, v1). Its flags are FlagOwnTicket, FlagOwnPlan, FlagLockedDefault, FlagDefaultEarly and
  FlagLockedTicket. A plan locked without FlagLockedTicket is from a build without the automatic ticket. Then the Options price
  stays until the next season (`TicketWaits`). The component holds the own values and the plan locked for one season (m_LockSeason, NoLock = int.MinValue).
- On the household: `SkiSeasonPassArea` (6 bytes, v1). It holds the sign that sold the pass and its flags: AreaFlagPool (bit 0) and
  AreaFlagPriced (bit 1, the pass counts its price). A version before bit 1 reads only bit 0. The price is `SkiSeasonPass.m_PricePaid`. A
  household that declined keeps the price it was offered there.

**Old saves.** A missing component, or flags 0 with no lock, resolves exactly to today's behavior: the Options ticket and
`DefaultPlan(Options pass price)`. This is the 1.0.3 calendar: on sale in months 1-4, +15 % from month 3. ResortBatch T284 sweeps it
against `SkiPassRules` at every position. SaveBatch SL-P3 checks it for a 1.0.3 save. A standing with no SkiSeasonPassArea (a 1.0.3
pass) is good at every area.

**Resolution.** Step 2a'''' `RefreshAreaPrices` resolves every live sign once per tick. The sign list is CopySigns, without the signs
that carry the game's `Temp` or `Deleted` tags. The result goes into `m_AreaPrices`: ticket, plan in force, next plan, phase, sale price, value left, demand,
destination fee and lesson price. `PriceRevision` (a hash) keys the gate watch and the SkiDaySystem snapshot. Consumers read
`AreaPriceOf(sign)`:
- the ticket job's per-slot prices.
- the pool sale.
- SkiDaySystem's AreaJob (Ticket, PassEarly, OnDefault).
- the stats row (contract 62).

**Season lock.** The first pass sold in a season copies the area's plan in force into the lock fields (`LockSold`). It takes the prices that the job
in flight sold at (`m_JobPrices`). So the player can correct a price in the sale months. A resort built in them does not keep the price of its
first trail. When nobody buys, the plan locks after the last month on sale, once the area has a price (`LockDue`, `Settled`). Without that lock
the area would take every pool pass until July. An edit never locks: a paused player can correct it. An area built after the sale months locks at its
first settled price. The price of a season never changes after somebody paid it. A sign
without the component then gets one with flags 0. From then on that season's prices follow only its planned rises. An edit (hub, or
an Options change) goes to the NEXT plan, so a price cut applies from the next season. The lock logs `Passes [plan] ...`.

**Automatic price.** With the Options price 0, the early price of the default plan is `DefaultEarly` = `AutoPassPrice(SeasonTicket)`, per area. It
follows the ticket, the attraction and the season dates until the lock. `Settled` holds back the sale until the area has its first
score, an attraction above 0 and a ticket. Otherwise a load would sell at the stand-in 600. An own edit of the rise or the months keeps
the default early price (`FlagDefaultEarly`, bit 3 of the plan's flags, `EditFlags`). Only an edit of the price itself clears the bit. The plan
still stores the price of that moment. A version before the bit ignores it and sells at the stored price.

**Edits.** The hub triggers setAreaTicket / Lesson / PassEarly / PassRise / PassMonths / UseDefault call `EditArea`. It
seeds the own plan from the next plan, sanitizes it, writes the component and updates the cache.

**Validity (`PassValidAt`).**
- A pass sold by an area on the default plan is a pool pass. It is good at the area that sold it. It is also good at another area when two
  things hold there. Its plan in force is the default one that season, and its early price is at most 25 % above the price paid
  (`OpensPrice`). So areas of 720 and 740 share their passes, and a pass of 260 opens no area of 1,200. A pass without AreaFlagPriced
  (sold before the rule) ignores the price. An area without a lock takes every pool pass, because its price can still move. Membership comes from LockedDefault while locked, else from !OwnPlan. The code reads the flags, never HasComponent.
- A pass sold because a nearer area is sold out is good only at the seller, like an own-plan pass (SkiLiftTicketSystem.Presale.md).
- An own-plan pass is good only at its own sign. When the sign is gone (a bulldozed one loads as Null), a pass of either kind
  is good at every area on the default plan.
- At another area, a holder pays the ticket (TicketJob `holder = standing == Holder && validHere`, ClaimJob `holderHere`).

**Value left.** From the start of the climate winter to its end, a buyer judges the price against the share of the winter still
ahead. The winter start is never earlier than position 5, so the default calendar never sees it. `Demand = s x
clamp01((12 t s - p) / (8 t s))`, and at s = 1 this is exactly PassFactor. There is no hard cap on late sales.

## The pass and the season dates

`SkiPassSeasonRules.cs` (1.2). `SkiSeasonSystem.PassSeasonOf(sign)` gives a `PassSeason` for the dates in force. It is worked out once per change and
cached. With the map's own dates it is `Automatic`: worth 1, the default masks, and the value left of the climate winter. So nothing changes there.

- **Snow months.** A calendar month counts from 0 to 1 by its mean air at the mean height of the trails. It is 1 at 5 C below freezing and 0 at
  5 C above. A month of the map's own season counts at least 0.25, because the winter's snow still melts then.
- **Worth** = the snow months of the player's season / those of the map's season, from 0.5 to 1.25. An unknown height gives 1.
- **SeasonTicket** = `PassTicket` x worth. The season pass is judged against it (demand, `LimitDemand`, SaleJob, TicketJob). The destination pass
  keeps `PassTicket`: a party stays for days, not for a season.
- **Sale months** of the default plan: the four months that end with the opening month, never before the turn of the pass year. The rise starts
  halfway. Two kinds of season sell in months 0 to 3 instead. One opens in the month of the turn. Of the other, at least half lies behind the turn.
  A pass sold up to such an opening would run out soon after it. The sale ends with the
  season's last month, so July to August sells in July and August. A sale of one month has no rise.
- **An own plan** follows the season too, until the player edits the month strip. Every price or rise edit stores the default masks (`EditSeed`), as the
  versions before 1.2 did. `Resolve` reads exactly those masks as "no months set" (`OnSeason`). So nothing new is saved. A player who picks
  exactly those months on the strip also follows the season.
- **Value left** with the player's dates: 1 up to the end of the opening month, then the snow months still ahead over all of them.
  After the opening month it is at most the value with the map's dates. Only a season with snow after the map's last month has more left.
  The limit does not hold in the opening month: the whole season is still ahead then.
- **A change in the middle.** The lock of a season holds the plan with its masks. So new months move the next sale, and no season sells twice. The
  worth and the value left follow at once for households that did not decide yet. The key of the pass year never moves.

## Worth of a day and the guests' budgets

**Worth of a day (1.2, `SkiWorthRules.cs`).** `Compose` works out `AreaPrice.Worth` = Q = clamp(attraction, 100, 300) / 100, in this one
place. The attraction is the one of the fully open area (`PresaleResult`), so it does not move with thaw, closed trails, staffing or a
power cut. Nothing is smoothed or saved. While the area has no score (the first ticks after a load), `WorthKnown` is false and Q is
`UnknownWorth(ticket)`, so the ticket reads as accepted. The gate, the outing check and the ski days wait for `WorthKnown`. The hub shows
"–" and a green track until then.
- The price curves stretch with it: `(240 Q + tolerance - price) / 200 Q` and `(300 Q + tolerance - price) / 200 Q` (`SkiDayRules`). At Q = 1
  they are the old ones for every price up to 200. The slider goes to 500, where the price is held.
- The residents' cap is 0.20 Q (`Chance`). The tourists' cap stays 0.30.
- `Judged` = min(ticket, 200 Q) is the ticket that lesson demand and lodge spend are judged against.
- `PassTicket` = min(ticket, `BestTicket`) is the ticket that the destination pass is judged against, and the season pass after the worth of the season. `BestTicket` =
  (240 Q + tolerance) / 2 earns the most from the ski-day curve. The pass plan locks for the season, the ticket does not. Without this
  bound a player sets a ticket nobody pays, sells dear passes and lowers the ticket (+52 % in Old Tappan). The tolerance is the best one of
  the lodges near the runs, open or closed (`PresaleTolerance`), so a lodge closed for the summer moves nothing.

**A guest's own budget (1.2, `SkiBudgetRules.cs`).** The readers of `AreaPrice.Worth` judge the price at `GuestWorth` = Q x budget, held between 1 and Q x Q. The
budget is a square root, so half the money does not mean half the price.
- Residents: `Household.m_Income` minus `PropertyRenter.m_Rent`, over the square root of the household size, against 0.6 of the middle wage.
  The game writes `m_Income` (wages after tax, benefits and pensions) and compares it with the rent itself. No income reads
  the smallest budget, also for a new household before its first update.
- Tourists: the money per person against half of the average purse of a new party (`m_TouristInitialWealthOffset`). The median party has spent
  almost half of its purse.
- `SkiDaySystem.BudgetRefs` reads both numbers from `EconomyParameterData` each pass, so economy mods and difficulties move them too.
- Both budgets lie between 0.7 and 1.4. The two references are set on measured incomes and purses of two cities (Corwen, Old Tappan).
  The average guest there accepts what the curve without budgets says, within 1.5 points at tickets of 130, 200 and 300.
  A city with lower incomes comes out below the curve, a richer one above it.
- The two limits protect small hills: at Q = 1 every guest has a worth of 1, as without budgets. The spread grows with Q, in full from about Q = 1.4, so
  there is no jump at an attraction of 100. A lower limit alone would let only the rich guests differ there, and small hills would earn more.
- The season pass is judged at the sale only (SaleJob, and TicketJob for the first arrival). A holder has P = 1 at the hill, so no budget counts twice.
- The destination pass keeps the area's curve. `DestShare` must give the same answer on every day of a stay, and the purse falls during it.
- The door check of an outing runs on the main thread. It gets the party's money and size from the rows of `SkiOutingSnapSystem`, so it waits for no job.
  The gate reads the live purse, which can be smaller by then. So the gate accepts a party that the door let in that day (`LetInAtDoor`, memory only).
- `ClaimJob` reads the money of the households, so it shares the `Resources` buffers with the vanilla systems that write them. The new waits, in either
  direction, are with `CityServiceUpkeepSystem`, `FireSimulationSystem`, `PropertyRenterSystem`, `ResourceProducerSystem`, `ServiceFeeSystem`,
  `StorageTransferSystem`, `TaxSystem` and `TradeSystem`. The cost is not measured yet.

## Ski lessons

This applies to a counted arrival at an OPEN gate (pass holder or not, resident or tourist). The ski area's Welcome Sign must have an ACTIVE ski school (Result.SchoolActive: installed, not BuildingOption.Inactive). Then each person counted gets one roll at LessonShare %. The roll is
`SkiMoneyRules.LessonRoll`, a stateless hash of household index, SkiDayRules.DayKey and the person's index. A taker pays LessonPrice =
the area's lesson price now. The taker pays from what remains of the household's money after the ticket or pass
(`SkiMoneyRules.LessonsPaid`), BEFORE the lodge spend. The system books the lesson like tickets (Book).

**The price of an area.** `AreaPrice.LessonPrice` = `SkiMoneyRules.AreaLessonPrice`. Without a price of its own, the area takes the
Options value `LessonMultiplier` x its lift ticket, as in every older save. The options page hides that value, but it still counts.
The hub's Finances view stores an own price in money (`SkiSetting.LessonPrice` on the sign). `SkiPassPlan` is a released
layout, so it does not grow. An own price moves in steps of 5 and is at most twice the area's default price (3 lift tickets at the
default multiplier). When the ticket gets cheaper, the lesson costs at most twice the new default. The stored price comes back with a
higher ticket. An edit applies at once (`EditLesson`).

**Demand.** `LessonFactor = clamp((9 d - 4 p) / 5 d, 0, 1.2)` for the price p and the area's default price d. It is a straight line like
`PassFactor`. It is exactly 1 at d, and 1.2 from 0.75 d down. At 2 d it is 0.2, the lowest value of the ticket curve. Income p x f peaks at
1.125 d, 1.3 % above the income at d. The numbers are design values. They put the peak near the default price for every multiplier.
- The roll is `LessonRoll(..., share, demand)`. It compares the hash in hundredths of a percent, and the whole percent leads. At demand 1
  the same people take a lesson as without a curve. An area without its own price keeps its lessons and income.
- A guest who takes a lesson at some price also takes one at every lower price.
- The school has no number of places. The limits are 1.2 x the share and one lesson per person.
- Fewer lessons also mean fewer residents who learn (`SkiAbility`).

## Game-sent tourist parties check the price (1.0.3)

A tourist arrival from the meeting scan is a vanilla attraction outing (`GuestArrival.OnLeisure` false, `TicketRequest.Outing` 1).
When it is not on a destination pass, it rolls `SkiDayRules.PartyStays(price, tolerance, household, DayKey)` before the ticket. The
factor is `PartyPriceFactor = clamp01((300 Q + tolerance − price) / 200 Q)`, Q = the worth of a day. At Q = 1
it is 1 up to the default ticket 100 plus the best lodge's tolerance (`SkiDaySystem.PriceToleranceOf`). At 200 it is 0.5. A party that fails walks away and pays nothing:
no ticket, lesson or lodge spend. `TicketResult.PriceTurned` is its people, booked in the ledger entry's `PriceTurnedThis`. That is
not the saved Month, so the count restarts at a load. At a factor of 1 there is no roll. A city at or below the default price keeps
its numbers exactly.
- Order in TicketJob: the destination pass first (a party on one paid for the season and never walks), then this check, then the ticket.
- Not covered: leisure-scan tourists. Those the ski days claimed were already priced at the claim (SkiDayRules.Chance with PriceFactor).
  Those that vanilla leisure sent on its own still come at any price, and the Options text says so.
- Logs: `Tickets [turned away] first` once per load. `Guests [month]` per ski area ends with "N turned away by price". DUMP totals.
