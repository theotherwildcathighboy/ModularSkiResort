# Playing the game

Part of the test bridge's reference (list of all sections: [README.md](../README.md)). Building by script: [building.md](building.md).

How the simulation works, as far as a test needs it. Each rule was read in the decompile of 1.7.0f1 and cites the file and line; folder names
are left out (`TransportLineSystem.cs` is `Game.Simulation/TransportLineSystem.cs`). A number in a prefab class is only a
default, and the shipped asset often holds another one. So "asset" marks the shipped value of 1.7.0f1, read with `node tools/testbridge/asset-values.mjs <class>`
([ops.md](ops.md)); a game mode or a mod can still change it. What was not checked says so.

## The most important fact: one second of moving is 20 seconds on the clock

People and cars move in real seconds, the clock runs 19.8 times as fast: **1 second of the simulation = 0.33 minutes on the clock**
(262,144 frames a day, `TimeSystem.cs:18`; 60 frames a second). So distance costs far more of the day than it looks:

| 1 km | Speed | Seconds | On the clock |
|---|---|---|---|
| on foot | 6 km/h (asset; `HumanPrefab.cs:43`) | 600 | **198 min** |
| by car or bus, no traffic and no stops | 50 km/h | 72 | 24 min |

- In a test: a stop 500 m from the door costs 99 minutes on foot before any wait. A line that comes every 300 s comes every 99 minutes on the clock.
  Judge a trip by the clock minutes of `trip` or `why`, never by the look of the map.

## Time

- **262,144 sim frames are one game day, and one game day is one month** (`TimeSystem.cs:18`). One game hour is 10,923 frames = 182 s. Path times,
  waits and line intervals are in these seconds. A "daily" number is a month's number.
- **At most 8 steps run per picture** and never more than speed x 2 (`SimulationSystem.cs:255`), and steps also wait for path results
  (`:231-246`). So speed 8 at 10 pictures per second gives 80 steps, not 480. Read `perf` `simFramesPerSecond`, not the speed.
- **What stands still:** speed 0, a dialog with the pause barrier, a window without focus (`TimeUISystem.cs:119-150`), a load. Placing, bulldozing
  and policies still apply while paused; vehicles, people and services do not. Popups and focus: README "What every run trips over".

## A citizen's day

A citizen without a purpose is asked every 256 frames and takes the first that applies (`CitizenBehaviorSystem.cs:874-950`): go to work or
school, sleep, shop for the household, leisure, go home.

- **Most workers have the day off.** On a given day the chance to work is min(40, 100 / sqrt(0.0005 x population)) percent
  (`WorkerSystem.cs:371-380`; 0.0005 is the asset's `m_TrafficReduction`). Up to 12,500 people: 40 %; 100,000: 14 %. Students follow the same rule
  (`StudentSystem.cs:337-345`). So rush hours grow far slower than the city.
- **Work** starts at the economy setting's hour (asset: 08:24, to 16:24), moved per person by up to one hour each way, plus 8 h for the evening and 16 h for the night shift
  (`WorkerSystem.cs:366-424`). People leave earlier by the length of their last commute.
- **Sleep** is about 21:00 to 04:12 plus up to 4.8 h per person, earlier for children and the old (`CitizenBehaviorSystem.cs:1219-1267`), and
  moves around the shift. Leisure trips are cut to the time left until sleep or work (`:487-560`).
- **The car:** adults and teens take a free car of the household when they leave (`:55-108`); it comes back to the household only at home (`:568-588`).
  - In a test: ask the person. `why citizen=<id>` gives hours, car, target and what is left of the trip in one line; `why near=x,z,radius` counts
    everybody on the way to a place.
  - "Has no car" in a trip record often means "another member has it". Count `CarKeeper`, not households with a car.

## Leisure and outings

- **Who looks for leisure:** the leisure counter (0 to 15) must be 9 or lower and leisure wellbeing below 76 (assets), then a roll; a
  failed roll blocks for 20,000 frames = 1.8 h (`CitizenBehaviorSystem.cs:512-525`, `:1162`).
- **Big cities go out less:** the outing happens with min(80, 200 / sqrt(0.0005 x population)) percent (`:528-533`). When that fails the counter
  is filled to 15, as if the person had been out. 100,000 people: 28 %.
- **How far:** the search ends at the smaller of a cost by need and time value x time left x 0.5 (`TripPriorityParametersData.cs:89-103`),
  and the way there and back plus the stay must fit into 1.2 x the time left (`LeisureSystem.cs:506-511`).
  - In a test: few guests in the evening is this rule, not a missing path. `pathprobe` tells the two apart for many
    residents, `trip citizen=<id> to=<building>` for one.
- **What kind:** 40 % a leisure district, else by age and income (`LeisureSystem.cs:902-941`). Tourists: 30 % an attraction, 40 % a district (assets).

## Attractiveness and tourists

- **One building:** attraction of the prefab and its upgrades x efficiency x (1 + terrain bonus in percent) x district policy, rounded
  (`AttractionSystem.cs:105-133`), again every 256 frames. No power, water or staff lowers it (signature buildings and other zoned ones keep it).
- **The city:** S = sum of (attractiveness squared) / 10,000, then 200 / (1 + exp(-0.3 S)) - 100, then the city modifiers
  (`TourismSystem.cs:92-104`), every 32,768 frames = 3 h. Squares: one 100 counts as much as four 50s, and past an S of about 10 more adds little.
- **Tourists wanted:** 15 x attractiveness up to 100, then 1,500 + 100 x log10(1 + excess) (`:171-180`). One household can come every 16 frames.
  The chance is 1 below 55 % of the target, falls to 0.05 at the target and is attractiveness / 1,000 above it, all x weather 0.5 to 1.5 (`:182-232`).
  - In a test: one more attraction in a city that is already at 100 brings no more tourists, it only changes where they go.
- **Where they stay:** a free hotel room beats every attraction (-5,000 against +5,000 cost), more free rooms are better, the price counts up to
  500 (`CitizenPathfindSetup.cs:65-95`). Without a hotel they leave after 19:12, without money for it after 16:48 (`TouristLeaveSystem.cs:62-69`).
- **When a hotel company closes,** its guests keep the dead company as their hotel and never look for a new one (`HouseholdBehaviorSystem.cs:519`
  excludes tourists). In the big test city that was 413 of 480 parties. Check `m_Hotel` against the living `LodgingProvider`s before you judge tourists.
- **Which attraction:** each gets a bonus of 100 x attractiveness x a random number from 0 to 1 against the path cost
  (`CitizenPathfindSetup.cs:912`). So a strong one wins often, never always, and distance counts through the path cost.

## Car, walking or transit

One search over all ways at once; the cheapest total wins. Cost = time x a + behavior x b + money x c + comfort x d (`CitizenUtils.cs:81-89`):

| Weight | Value | So |
|---|---|---|
| time | 5 x (2 - 1.75 x leisure counter / 15) per second, 10 down to 1.25 | a person in need of leisure hurries |
| behavior | 2 | crossing without a crosswalk, forbidden turns |
| money | 2,500 x household size / its daily consumption (at least 250) | poor and large households avoid fares and fees |
| comfort | 1 to 3, fixed per person | bad stops, turns, parking |

- **A cim compares the whole trip:** walk to the car, drive, park, walk on. Transit is walk, wait, ride, walk. The costs besides the time
  (assets `CarPathfind`, `PedestrianPathfind`, `TransportPathfind`, one set per kind of lane; the lane's prefab names its own):

  | | Time | Behavior | Money | Comfort |
  |---|---|---|---|---|
  | walk 100 m on a sidewalk (on a path: half) | its seconds | | | 100 |
  | cross at a crosswalk; without one | 0; 25 s | 0; 125 | | 20; 70 |
  | drive 100 m | its seconds | | 1 | |
  | park at the curb | 100 s | 100 | 10 x fee | up to 200 |
  | park in a lot or a garage | 0 | 0 | 10 x fee | up to 200 |
  | board at a stop, each time | 5 s and the wait | | 10 x ticket | 200 x (1 - comfort of the stop) |

  - So walking is dear twice: 1 km costs 600 s and 1,000 comfort. A boarding at a plain stop costs 180 to 540 beside the wait.
    A lot beats the curb by far.
  - Comfort of a stop: 0.1 the plain bus and tram stops, 0.4 to 0.5 the better bus stops; a station covers mostly 0.3 to 0.5 of the rest, x its efficiency
    (`TransportStopSystem.cs:69-78`, `TransportStationAISystem.cs:84`, assets). The better stop saves 60 to 240 per boarding; a ticket of 8 costs 80 x the money weight.
- **The cap:** a trip above 8,000 x priority / 128 finds no path: going home 12,000, work and school 6,000, shopping and tourist sights 4,000, leisure
  4,000 to 12,000 (`TripPriorityParametersData.cs:91-94`, asset). At a time value of 10 that is at most 400 s = 2.2 game hours for 4,000, and
  less with what the trip costs beside the time: 1 km to a shop on foot is 7,000 and more for a person in a hurry, 1,750 to 3,750 for one with time.
- **The cost of a trip is gone once it starts** (`TripNeededSystem.cs:1582-1586`), only the path stays. `why` then adds up the path that is left.
- **The time in the game's answer has no waits**: `PathInformation.m_Duration` is length by speed; waiting at stops is only in the cost. `why` adds
  the expected wait (`waitS`).
  - In a test: `trip from=x,z to=x,z` (then `trip`) gives cost and time by car, transit and on foot. Ask it before and after a change, at the same hour.
- **Traffic is learned slowly.** The search uses a lane's measured speed (`PathUtils.cs:61`), kept in four slots around 0, 6, 12 and 18 h
  and mixed in 32 times a day by at most one eighth (`TrafficFlowSystem.cs:68-73`, `:315-317`, `:320`). After a change of the roads a slot is about
  63 % there after one game day.
  - In a test: compare trip times only from the second day after a change, and the same hours of the day. The way of a trip is
    searched at its start with the speeds learned until then.
- **Taxis** cost up to 320 s of waiting where few are near (`PathUtils.cs:1249-1252`).

## Transit lines and depots

Read with `transit`, change with `transit action=set line="Tram 1" vehicles=17`, build with `line action=create` (ref/building.md, "A transit line").

- **The slider sets the interval, not the vehicles.** Target = round(round-trip time / interval), at least 1 (`TransportLineSystem.cs:906-914`), and
  the panel cuts a wish at the slider's end without a word (`RouteModifierInitializeSystem.cs:131-134`). A longer or slower line gets another target
  by itself.
- **The round trip for the target is the one without delays**: each way at its path time plus one stop time per stop (`TransportLineSystem.cs:452`,
  `:470`). So the slider's end is a shortest interval, and the most vehicles grow with the length of the line: twice the round, twice the most. A jam
  never raises the target. It raises the interval, because that is the measured round (`:468-469`) shared by the target (`:189-190`), at most 10 times
  the wanted one.
  - In a test: a short line that is full at its maximum needs a second line, a longer round or larger vehicles, not the slider.
  - Example: a round of 1,200 s with a shortest interval of 100 s allows 12 vehicles; the same line with 1,800 s of real round has 12 vehicles every
    150 s.
- **All lines of a type share all depots of that type**, wherever they are, when a way exists (`TransportPathfindSetup.cs:89-100`). A line asks for
  one vehicle at a time, every 256 frames, while it has fewer than its target (`TransportLineSystem.cs:220-228`). Vehicles too many leave the line,
  the one with the longest mileage first (`:314-360`).
  - In a test: raising one line can empty another. Look at `warnings` and `free` before you call a line slow. More depots, not more target.
- **What a depot can send:** capacity x efficiency - vehicles out - vehicles in maintenance (`TransportDepotAISystem.cs:240-353`). Capacity (assets, with all
  extensions in brackets): bus depot 25 (35), tram 10 (15), subway yards 10 (15) and 5 (9), rail yards 10 (15) and 8 (16), ferry 20 (30), taxi 25 (35) and 8 (12). A vehicle past its
  maintenance distance leaves its line at a stop and goes home (`TransportTrainAISystem.cs:312-315`, `:925-933`), and the line asks for another one.
  With empty depots that one goes to whichever line asks first. That fits the seen loss of one line while another was raised (reasoned, not measured).
- **The interval at the slider's middle** (100 %, asset `TransportLinePrefab`): bus and tram 45 s, subway 60, train and ferry 90, ship and plane 150. The end
  (200 %) halves it, so a bus line has at most one bus every 22 s. Stop time: 1, 2,
  4, 10 and 10, 30 and 30 s.
- **The interval in the panel counts the target.** With fewer vehicles the real one is interval x target / active: `intervalNowS`.
- **What a waiting cim expects:** the larger of half the interval and the measured average wait at that stop, minus the stop time
  (`PathUtils.cs:1571-1573`). So a stop with a bad past stays unpopular until its average falls, and a new line needs some hours to fill.
- **A line can have all its vehicles and still be too small:** the last lines of `transit` name the queues that its free seats cannot
  take, and `why line=` says what helps. A shorter route alone does not: the most vehicles shrink with the round, so the seats per hour stay.
- **The ticket** counts twice. In the choice of the way it costs 10 x price x the money weight at every boarding (`PathUtils.cs:1575`,
  asset; money weight in "Car, walking or transit"). In money, the household pays the full price at each boarding, a change
  of lines too, and the city gets it at once (`ResidentAISystem.cs:3185`, `:4116-4131`). The budget adds the fares of the day once more (last
  section). Without the ticket policy the price is 0 (`TransportLineSystem.cs:179-185`).
  - Example: price 10, a household of one that consumes 2,500 a day (weight 1): 100, the same as 10 s for a person in a hurry and 80 s for one with
    time. With a consumption of 250 the weight is 10, and the ticket is worth 100 to 800 s. So a price drives away the poor, large families and short
    rides first.
  - The slider goes from 1 to 50 and starts at 8 (asset `Route Ticket Price`).
  - No other rule reads the price: riders change only as far as another way (car, on foot, another line) becomes cheaper. A line without a rival keeps
    them.
  - In a test: change the price, then compare `riders` and `waiting` at the same hour of the next days. The income is the fee "public transport" in
    the budget.
- **Who gives up:** after 5,000 timer units at a stop (about 670 s by the game's own estimate) the person looks for a way without
  transit (`ResidentAISystem.cs:1631-1647`). People waiting for hours are the sign of missing vehicles, not of missing demand.
- **Day and night:** a trip that starts between 05:30 and 21:30 uses lines that run by day, else lines that run by night (`RouteUtils.cs:575-583`). A
  line that switched off has a target of 0.

## Traffic: lights, lanes, hierarchy

- **Where lights stand:** at a node without roundabout and level crossing, when one of its roads prefers lights, at least three roads meet, two lead
  in and one leads out; with a crosswalk two roads are enough (`CompositionSelectSystem.cs:565-588`, `:943-957`). The road upgrade removes them.
- **One tick of a light is 64 frames = 1.07 s** (`TrafficLightSystem.cs:731-734`, `:750`). A green lasts at least 2 ticks. From then on it goes to a
  group with a higher claim, and from 6 ticks to the next group in the round with the same claim (`:209-222`). Every change costs 4 ticks: ending 2,
  changing 1, beginning 1 (`:271-330`, `:200-208`). A group with a lower claim than another waits, and one that nobody asks for is skipped
  (`:360-438`).
  - So with traffic from all sides a group has green for about 6 of every 10 ticks x the number of groups: 30 % with two groups, 15 % with four. Fewer
    roads at a node, or fewer allowed turns, give more than another lane. A roundabout has no lights at all.
- **What the pathfinder sees:** length by the smaller of the car's and the lane's speed, less the learned slowdown (`PathUtils.cs:54-63`), plus small
  costs for turns, U-turns, curves and crossed lanes (`:926-960`, asset: comfort 1 a turn, 2 a crossed lane; a U-turn 10 and behavior 40, 600 where it is not
  allowed). There is no cost for the class of a road and none for a light; only tiled streets cost 1 behavior and 0.1 comfort per meter. So hierarchy works only through speed limits: traffic takes the short cut through a neighborhood whenever it is quicker by the clock,
  and a light is known only from the time cars lost there.
- **Lanes:** a car picks its lane by the vehicles ahead of it on each lane, and a change of lane costs 1, or 5 where the road does not allow one, x 7
  before a turn (`CarLaneSelectIterator.cs:80`, `:157-162`). So cars sort themselves early and stand in the lane of their turn while the next lane is
  free. More lanes help where cars go straight on, not where most of them turn into one lane.
- **The slowdown of a road is shared by its lanes:** the lanes that run side by side get one value (`TrafficFlowSystem.cs:135-187`), learned slowly
  ("Car, walking or transit").
- **The jam icon** comes when at least 10 vehicles hold each other up in one group for some rounds of 64 frames (`TrafficBottleneckSystem.cs:237`,
  `:371-392`, `:451-454`). It marks the front of the queue, so look at the node ahead of it.
- **Stuck** is something else: a ring of vehicles that block each other, or a chain of 100, all nearly at rest (`StuckMovingObjectSystem.cs:99`,
  `:171-204`). The game then clears it by force: buses and trucks are deleted, the truck's delivery is canceled, and a private car lets its people out
  and is parked (`TransportCarAISystem.cs:352-363`, `DeliveryTruckAISystem.cs:720-744`, `PersonalCarAISystem.cs:290-322`). A line that loses vehicles
  in a jam has this cause.
  - In a test: read a jam in this order: the icon's node, how many roads and turns it has, `why citizen=` for a driver in the queue, then `trip`
    through it at two hours of the day.

## Parking

- **A car needs one free place that is long enough**; the search sees the free length of each lane at that time (`PathUtils.cs:1198-1229`). With
  no place near the goal it takes one farther away and the person walks. So full parking shows as long walks before it shows as failed trips.
- **The fee counts as money** x the money part of the parking cost (`:1243-1245`, garages `:1390-1392`). That part is 10 for the curb, lots
  and garages (assets), so a fee weighs as much as a ticket of the same price. The fee sliders go from 1 to 50 and start at 10.
- **Cars of the household stay where they were parked** until that person comes back; at home the game may move one that stands too far away
  (`CitizenBehaviorSystem.cs:568-588`).
  - In a test: a full lot at night means nobody drove home. `parking near=x,z,radius` counts spaces, free places and whose cars
    stand there.

## Services

- **Nothing comes by a timetable.** A building asks when its need passes a limit, for garbage 400 units (`GarbageAccumulationSystem.cs:232`,
  asset). The dispatchers look every 16 frames, each request in its turn; one that finds nobody waits twice as long after each failure
  (`SimulationUtils.cs:170-188`). So after a fix (road, power, a new depot) the old requests can take a while: give it three hours on the clock (255 rounds of
  128 frames at most).
- **Everything runs on efficiency:** staff, power, water, budget and upgrades lower the vehicles a building can send, in the same way as above for
  depots (`BuildingUtils.cs:456-459`). `usable` below `owned` in `transit` is this.
- **The road carries everything:** a building joins the road whose edge lies within 8.4 m of the middle of its front (`RoadConnectionSystem.cs:516`), and
  without a power line or pipe of its own it takes power, water and sewer from that road (`DispatchElectricitySystem.cs:94-114`). One missing
  road gives three complaints.
  - In a test: `why building=<id>` gives the cause, not the complaint: the distance to the nearest road, a cable that is full, a city that makes too little.

## Zoning demand, land value, rents

They form a loop: services and transit raise land value, land value raises rents, rents push out who cannot pay, and free homes lower demand.

- **Homes, the wish to move in** (at most 200) is a sum (`ResidentialDemandSystem.cs:113-141`; numbers of the asset):
  - about 20 always, and 2 per point of happiness above 50 (below 50 it takes away, at most 40);
  - twice (10 less the average tax rate), and 15 less the unemployment in %;
  - up to 10 for free study places (1 per 100), and up to 40 for free simple jobs or 20 for skilled ones. Jobs count from more than 10 % free, and a few above that
    give all of it;
  - homeless households take away 10 each, up to 20; in the bar of dense homes they add up to 15.
- **Homes, the bar per density** = half of that wish + the same reasons again + twice the free homes: 100 x (7 % of all homes - free homes) / (7 %
  of all homes) (`:142-145`, `:164-166`, `:185`). With more than 7 homes in 100 free, this term is below 0 and the reasons no longer count again.
  With 14 in 100 free the demand of that density is 0, however happy the city is.
  - In a test: no homes are built = look at the empty ones first. `demand` (Unlimited demands) hides all of this.
- **Shops:** each good asks for shops when the stores hold less than 40 % of their stock (asset), x (1 - 5 % per point of tax above 10), and only when no free
  shop fits it (`CommercialDemandSystem.cs:180-201`). Hotels ask when half the number of tourists exceeds the rooms (`:187-190`).
- **Where a building grows:** any demand of 1 or more is enough; then size, fit and the score of the place decide (`ZoneSpawnSystem.cs:315-346`). The
  score of homes falls with pollution, with missing shops and jobs near by, and with land value per home (`ZoneEvaluationUtils.cs:221-227`). So dear
  land builds dense houses first, single homes last.
- **Land value has two forms.** A road edge has the value of its services: health, schools, police, shops, buses, and tram or subway with ten times
  the weight of buses (`LandValueSystem.cs:175-213`, weights `LandValuePrefab.cs:14-50`), 32 times a day by 60 % of the difference. The map cell,
  which the info view shows, adds attractiveness, view and telecom, less pollution (`:98-145`).
- **Rent** = (land value of the building's road edge x 0.35 + 0.5 x level) x lot cells x space factor / homes in it; shops 0.7 and 3, industry 0.5
  and 0.8 (`PropertyUtils.cs:445-463`, `RentAdjustSystem.cs:248-277`, numbers of the asset), set 16 times a day. The pollution of the cell
  does not lower a rent directly, a subway stop raises it.
- **When rent hurts:** a building shows "High rent" when over 70 % of its renters cannot pay it from a day's income and savings and it has free homes
  (`RentAdjustSystem.cs:325-331`). A household looks for another home most often when rent is far outside 30 to 70 % of its income
  (`HouseholdBehaviorSystem.cs:206-227`) and leaves the city below -1,000 of savings plus income, when unhappy or without an adult (`:172-177`).
- **Levels:** while the renters together can pay the upkeep, the condition rises until the next level, else it falls until the building is abandoned
  (`BuildingUpkeepSystem.cs:185-292`). A higher level asks more rent.
  - In a test: after a new line or school wait some game days for rents, then for levels. `entity` on a household shows its `PropertyRenter.m_Rent`.

## What makes a city lose money

- **The budget is paid in 1,024 small parts a day** (`BudgetApplySystem.cs:58`, `:74`): what the panel shows for a month is what one game day brings.
  Fares seem to count twice: at once at the boarding, and again as the budget's income "public transport" (`ServiceFeeSystem.cs:195-196`,
  `CityServiceBudgetSystem.cs:235-236`).
- **Income:** taxes on homes, shops, industry and offices; fees for power, water, garbage, health care, schools, parking, transit and leisure;
  exported power and water; the subsidy of a game mode (`CityServiceBudgetSystem.cs:211-262`).
- **Expenses** (`:133-209`):
  - upkeep of services. The budget slider scales only the money part of the buildings' upkeep. Roads, tracks and pipes and the bought goods cost the
    same at any slider (`:600-617`, `:1194-1208`). Too many or too wide roads are a loss that no slider takes back.
  - loan interest per day: 2 % of the debt for a small loan up to 20 % for one as large as the credit line (`LoanSystem.cs:152-172`, numbers of
    the asset). The interest pays nothing back.
  - power, water and sewer from outside, a tax rate below 0 (a subsidy), police, ambulances, garbage, hearses and fire engines from outside when that
    option is on, and the upkeep of bought map tiles.
- **So the usual loss** (reasoned) is a city that builds for more people than it has: most of the upkeep starts on the first day, while taxes come
  with people and companies. A lower slider also lowers efficiency (`CityServiceEfficiencySystem.cs:59`; asset: 50 % of the money gives 25 % efficiency,
  150 % gives 125 %), and with it the vehicles of a depot ("What a
  depot can send").
  - In a test: read `money` twice, one game day apart, with nothing built in between. That difference is the balance; the panel is an estimate.

## The first hour of a new city

Read first (the code with its line, the numbers of the shipped assets, sums marked as reasoned), then played once: "As played" below. How to start one:
[start.md](start.md), "A new city". `br city` shows where it stands.

**Money.** The city starts with 1,000,000 (asset; `CitySystem.cs:105`), every tax at 10 % (`TaxSystem.cs:319`), no debt and no credit. There is **no
subsidy** in the normal mode: only a mode with `m_EnableGovernmentSubsidies` pays a share of the expenses, and only while the balance is under its
threshold (`GameModeGovernmentSubsidiesSystem.cs:75-91`; off in NormalMode, on in EasyMode). A month is one game day.

**Milestones** come from XP (`MilestoneSystem.cs:71-92`). The reward is added to the balance at once, the credit line grows by the credit (`:100-106`).

| | XP in all | Reward | Credit | Points | Tiles | Opens |
|---|---|---|---|---|---|---|
| start | 0 | | 0 | 0 | the start tiles | small roads, low density homes and shops, industry, farms and forestry, power, water and sewer |
| 1 | 750 | 25,000 | 100,000 | 1 | 3 | **taxes, loans, service budgets**, statistics, map tiles; row houses, medium roads; garbage; health and deathcare |
| 2 | 2,500 | 50,000 | 150,000 | 2 | 4 | medium homes; schools; parks |
| 3 | 4,800 | 75,000 | 200,000 | 3 | 5 | police; fire |
| 4 | 8,300 | 100,000 | 250,000 | 4 | 6 | offices, low rent homes; transit; policies, districts; landmarks; natural disasters |
| 5 | 13,600 | 125,000 | 400,000 | 5 | 7 | mixed homes; post and telecom |
| 8, 9, 10 | 46,700, 65,700, 89,700 | 200,000 to 250,000 | 700,000 to 900,000 | 8 to 10 | 10 to 15 | dense homes, dense shops, dense offices |

A service opens with its first building; the others cost development points (`DevTreeSystem.cs:35-43`), for example crematorium, battery, roundabouts 1 each.

- **XP** (`XPAccumulationSystem.cs:41-76`, asset): 1.5 per inhabitant above the highest number so far, and from 10 people on 22.4 x happiness a day,
  about 1,100 at happiness 50. A service building gives its own once built (50 to 300, `XPBuiltSystem.cs:52-79`), the first powered consumer 25
  (`:172`), roads and lines a little per 112 m (`NetXPSystem.cs:254`; deleting first and building in one step nets out).
  - In a test: milestones 1 to 3 need little more than waiting: power, water and sewer are about 250 to 300 XP, 500 people 750, two days 2,200 (reasoned).

**What the first 1,000 people need, in this order:**

1. **A road from the highway.** People, goods and trucks come in by it. A house needs its road at the front ("Services").
2. **Power.** Wind turbines feed the low-voltage line, so roads carry it at once (their connection is low voltage). The coal plant and power from outside come
   at high voltage: that needs the transformer (30,000, 3,000 a month). Without power: 20 wellbeing lost over 32 updates, and shops lose half their
   efficiency (assets).
3. **Water and sewer**, at the same time. No water costs 20 health and 20 wellbeing, no sewer 10 and 20. No map has water from outside, so the pump must do it.
   The outlet belongs downstream of the pump. A water tower needs neither river nor ground water nor power.
4. **Homes, then a little industry and shops.** Jobs keep the unemployment under 15 %, where it starts to lower demand.
5. **Garbage and a clinic at milestone 1.** A person makes about 28 units a day (`GarbageAccumulationSystem.cs:535-558`, asset), a house asks for a truck at 400
   and the people mind from 1,500 on, so this can wait days. While garbage is locked it does no harm (`CitizenHappinessSystem.cs:1388-1398`).
6. **School at 2, police and fire at 3.** One small building each. Transit opens at 4.

**What it costs** (assets; every worker adds a wage of 1,200 to 3,000 a month by schooling, `CityServiceUpkeepSystem.cs:628-642`):

| | Build | Month | Jobs | Makes |
|---|---|---|---|---|
| Wind turbine, 3 sizes | 8,500 / 17,000 / 25,000 | 2,500 / 5,000 / 7,500 | 0 | up to 20,000 / 40,000 / 60,000, in weak wind far less (third power, `PowerPlantAISystem.cs:542-547`) |
| Small coal plant | 100,000 | 5,000 and its coal, 20,000 units at full output | 37 | 200,000 |
| Water tower, 3 sizes | 20,000 / 30,000 / 60,000 | 5,000 / 7,500 / 15,000 | 0 | 10,000 / 15,000 / 30,000 |
| Surface pump, ground water pump | 25,000, 40,000 | 5,000, 10,000 | 8, 16 | 100,000, 75,000 |
| Sewage outlet | 25,000 | 10,000 | 0 | 100,000 |
| Landfill | 70,000 | 15,000 | 30 | |
| Clinic small, large | 30,000, 60,000 | 10,000, 20,000 | 6, 18 | |
| Cemetery | 42,000 | 12,000 | 10 | |
| Elementary school small, large | 40,000, 100,000 | 5,000, 12,500 | 20, 50 | |
| Fire house | 120,000 | 10,000 | 12 | |
| Police station small | 100,000 | 15,000 | 8 | |
| Pocket park | 1,500 | 400 | 0 | |
| Taxi depot small, bus depot | 35,000, 150,000 | 3,500, 31,000 | 8, 40 | |

Roads and lines cost per 8 m, to build and per month (`NetUtils.cs:641-652`); the tool's tooltip has the price. What is torn down pays back 25 % within the first
hour on the clock, 10 % within 12 hours, 5 % within a day, then nothing (asset).

- **Use:** a person in a level 1 house takes about 15 units of power without schooling and 10 with some, and 2.5 of water (`FlowUtils.cs:27-66`, assets), power
  twice as much at -18 C (`AdjustElectricityConsumptionSystem.cs:153-155`). So the smallest turbine in full wind carries 1,300 people in mild weather
  and half in deep winter; build for the winter (reasoned).

**What a person brings** (reasoned from the assets): power 0.2 per unit = 2 to 3 a month, water and sewer 0.5 each = 2.5, and from wages the tax on what is over 1,000 a
month (`PayWageSystem.cs:154-162`, asset): 20 to 200 per worker at 10 %. Shops and industry pay on their profit. So 1,000 people bring some tens of thousands a month: enough
for the first power, water and sewer (about 30,000 with wages), hardly for a staffed service. Until then the start money pays, and that is normal.

**When demand appears and goes.** The rules are in "Zoning demand, land value, rents". For an empty city they give: homes 100 at once, because no home is free; shops and industry
high too, because every good is missing (`CommercialDemandSystem.cs:176-179`, `IndustrialDemandSystem.cs:155`). It goes when more than 7 homes in 100 stand empty, when more than 15 % have no job, when
happiness falls under 50, or when a tax passes 10 %. The bar shows no reason for a missing road or pump: that shows at the building.
  - In a test: zone in small steps. A big area fills only as fast as people arrive, and empty homes switch the demand off.

**Loans and taxes** open at milestone 1. The first line is 100,000. Interest is 2 % a month for a small part of the line and 20 % for all of it: 100,000 borrowed costs 20,000 a month, 50,000
costs 5,500 (`LoanSystem.cs:152-172`). The line grows with each milestone and the rate falls with it. Taxes go from -10 to 30 % (asset); each point over 10
takes 2 from the wish to move in, and 5 % of the demand for shops.

**How a new city goes broke** (reasoned). Nothing closes at a balance below 0: no rule was found that asks for it. But whatever costs more than the balance
cannot be built (`ValidationSystem.cs:1459-1478`), so a city without income is stuck.

- **Services before people.** Clinic, school, fire house and police, the smallest of each, are 40,000 a month and some 70,000 more in wages (46 jobs), for 1,000 people
  or for 10,000.
- **Power from outside.** It costs 1 per unit and sells at 0.2 (assets), so each imported unit loses 0.8. Selling own power abroad brings 0.25.
- **A large plant early.** The small coal plant, fully sold in the city, takes in 40,000 a month and pays 37 wages, coal and 5,000.
- **Too much road, and bought tiles.** Tiles cost a monthly upkeep that rises with their number (`MapTilePurchaseSystem.cs:425-428`; the start tiles are free). No slider lowers either.
- **A loan at the full line**, taken to pay the running loss.
- **Cure:** stop building, look at the expenses in `br city`, let homes fill, set the budget of half-used services to 75 to 90 %, a tax point or two, and only then a loan.

**As played** (one city in the normal mode, map Mountain Village, December 2026; a month is a game day):

| Game time | People | Balance a month | What changed |
|---|---|---|---|
| 1.5 hours | 23 | -23,000 | power, water and sewer stand, homes fill at once |
| day 3, 02:00 | 750 | +48,000 | milestone 3; half of the workers without a job |
| day 3, 13:00 | 870 | +89,000 | an industry quarter: everybody has a job |
| day 3, 24:00 | 1,830 | -72,000 | large clinic, cemetery, landfill, large school, police, fire: 285,000 a month in services |
| day 4, 09:00 | 3,600 | +172,000 | more industry, shops and offices; police, fire and garbage at 75 % |
| day 5, 15:00 | 6,070 | +409,000 | homes in the west, a second street from the highway |
| month 9 (March) | 7,900 | +1,019,000 | nothing built for three months; the balance 0.9 to 3.9 million |
| month 12 (June 1) | 9,870 | +848,000 | left alone; happiness 43, unemployment 8 % |
| June, 11:00 | 10,200 | +872,000 | a quarter, more industry, two bus lines: unemployment 1.6 % |

- **Industry pays for the town:** 263,000 of 503,000 income with 3,600 people, homes 102,000, shops 77,000, offices 28,000. Zone it before the second service.
- **The largest of each service is a trap.** `tool` and `__place` take the name with 01, which is often the large one (school 100,000 instead of
  40,000, police 160,000 instead of 100,000). `prefabs match=School facts=true` shows price, upkeep and LOCKED first.
- **Unemployment jumps with each quarter of homes** (0 to 25 % in some hours) and falls a few hours after industry and shops are zoned.
- **Wind in a valley** gives 5 to 30 % of the plate. The regional power line is the better source: a transformer beside it (30,000, 3,000 a month) and one
  high-voltage piece to its pylon, then 1 per unit: 17,000 a month for a third of the power of 1,500 people.
- **A shortage of power shows at the last buildings**, not at the plant. `city` says `power makes, used`; look there first when a lift or a pump says "no power".
- **A lift station near a street takes power from it. With a cable of its own it no longer does.** A cable from an unpowered lift to a powered one
  switched both off, until the cable itself reached the street. So always run the cable to the street, not to the neighbor.
- **A low-voltage line needs its end ON the street**, past the curb. At the curb it says "Powerline not connected".
- **Zoning over a street that has homes** also changes the lots behind them: those houses are condemned. Zone the old type again and they stay.
- **A milestone stops the clock** with its window. `run 8` closes it; `watch` does so after a minute.
- **The fee income in the economy panel jumps.** It is the money of the last 1/128 day times 128: one sale of 960 shows as 122,880 a month
  (`ServiceFeeSystem.cs`, `FeeToCityJob`). The balance gets the right sum.
- **After the first 5,000 people money is no limit.** From then on the town earns more than one player builds. What stops growth is empty lots and jobs:
  look at `city` once a month, zone homes while their demand is 100, and industry or offices when unemployment passes 7 %.
- **The first queue on the highway comes with 3,500 people:** the whole town uses one crossing. A second street from the interchange, and no traffic light
  on the crossing in front of it (the game puts one there by itself), cleared it.
- **Two bus lines fill at once.** A depot (150,000) and two one-way round lines of 9 stops with 5 buses each: after 8 hours 230 people wait, one line
  is over its seats. All of it costs 93,000 a month, wages included.
- **A line fills when it joins homes and jobs directly.** Two lines with a detour to an attraction ran empty for months, three direct ones had riders in an hour.
  Read where homes, jobs and shops stand (`dump` of residential buildings and of `Game.Companies.WorkProvider`) before you draw a line.
- **The interval of an empty line does not move.** The game takes the travel time between stops from buses that board there (`TransportLineSystem.cs:468`). After a jam
  an empty line can keep a bad value. A new line starts fresh.
- **Every crossing with a medium road gets a traffic light by itself.** In a small town they cause the evening jam: `__lights` takes them off.
- **Shops belong next to the homes.** With all shops on the far side of town the whole population drives there on top of the way to work.
- **Importing power stays the cheap way** for a town of 10,000: 77,000 a month for half of it, while the gas plant costs 300,000 a month plus its gas.
- **A zone that reaches over the front row** of another zone condemns those houses at once (17 of them, twice). End it behind the row.
- **An attraction outside the center gets few people on foot:** 1.2 km were 3.2 hours on the clock. A bus line past it is the first thing it needs.
- **A hospital and an incinerator double the water use** of a town of 13,000 (30,000 to 60,000 units). 833 houses were dry within an hour. Look at the water
  figures in `city` before a big building; one river pump (25,000) gives more than four water towers.
- **The pump stands upstream of the sewage outlet,** and far enough: the dirty water also spreads a little against the banks. The water view shows it.
- **The hospital is the dearest thing in a small town:** health care went from 150,000 to 725,000 a month.
- **Farm fields stand in the way of a new street.** `net` reports "Overlapping items" on ground that looks empty; the farm's area reaches over it.
- **A net torn down paid nothing back** in a paused city with the owner's mods, for a street and for a snow shed alike, right after it was built.
  The asset numbers above promise 25 % in the first hour. Cause not known; do not count on the money.

## Not verified

- Industry and office demand, the choice of an industry by its goods, and how exports weigh in.
- How the lanes of a crossing are put into groups of a light, and which of them may extend a green.
- Whether a depot's vehicles cost upkeep of their own beside the building's.
- That fares count twice: read in the code, not measured. Test: one paid line, `money` twice a day apart, with the ticket policy on and off.
- Whether the bonus of an attraction counts against the cost cap of its trip.
- Whether a driver changes the way in a jam, and what a car does when its chosen place was taken meanwhile.
- How mods change these systems: Tourism Overhaul replaces the tourist spawner, others may replace more.

## Rebuild a ruin

Select the ruin (`selectedInfo.selectEntity`), then `engine.trigger('DestroyedBuildingSection.toggleRebuild')`. The Upgrade Tool opens and one
click on the ground pays and rebuilds. The entity stays the same. A lift whose station was rebuilt runs again without another step.
