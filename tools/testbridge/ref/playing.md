# Playing the game

Part of the test bridge's reference (list of all sections: [README.md](../README.md)). Building by script: [building.md](building.md).

How the simulation works, as far as a test needs it. Each rule was read in the decompile of 1.7.0f1 and cites the file and line; folder names
are left out (`TransportLineSystem.cs` is `Game.Simulation/TransportLineSystem.cs`). A number called "default" is the prefab class's: the
shipped asset can hold another one, so read it in the game before you build on it. What was not checked says so.

## The most important fact: one second of moving is 20 seconds on the clock

People and cars move in real seconds, the clock runs 19.8 times as fast: **1 second of the simulation = 0.33 minutes on the clock**
(262,144 frames a day, `TimeSystem.cs:18`; 60 frames a second). So distance costs far more of the day than it looks:

| 1 km | Speed | Seconds | On the clock |
|---|---|---|---|
| on foot | 6 km/h, the default (`HumanPrefab.cs:14`, `:43`) | 600 | **198 min** |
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

- **Most workers have the day off.** On a given day the chance to work is min(40, 100 / sqrt(0.0004 x population)) percent
  (`WorkerSystem.cs:371-380`; 0.0004 is the default `m_TrafficReduction`). 100,000 people: 16 %. Students follow the same rule
  (`StudentSystem.cs:337-345`). So rush hours grow far slower than the city.
- **Work** starts at the economy setting's hour, moved per person by up to one hour each way, plus 8 h for the evening and 16 h for the night shift
  (`WorkerSystem.cs:366-424`). People leave earlier by the length of their last commute.
- **Sleep** is about 21:00 to 04:12 plus up to 4.8 h per person, earlier for children and the old (`CitizenBehaviorSystem.cs:1219-1267`), and
  moves around the shift. Leisure trips are cut to the time left until sleep or work (`:487-560`).
- **The car:** adults and teens take a free car of the household when they leave (`:55-108`); it comes back to the household only at home (`:568-588`).
  - In a test: ask the person. `why citizen=<id>` gives hours, car, target and what is left of the trip in one line; `why near=x,z,radius` counts
    everybody on the way to a place.
  - "Has no car" in a trip record often means "another member has it". Count `CarKeeper`, not households with a car.

## Leisure and outings

- **Who looks for leisure:** the leisure counter (0 to 15) must be 13 or lower and leisure wellbeing below 76 (defaults,
  `LeisureConfigPrefab.cs:137-141`), then a roll; a failed roll blocks for 20,000 frames = 1.8 h (`CitizenBehaviorSystem.cs:515-525`, `:1162`).
- **Big cities go out less:** the outing happens with min(80, 200 / sqrt(0.0004 x population)) percent (`:528-533`). When that fails the counter
  is filled to 15, as if the person had been out. 100,000 people: 32 %.
- **How far:** the search ends at the smaller of a cost by need and time value x time left x 0.5 (`TripPriorityParametersData.cs:89-103`),
  and the way there and back plus the stay must fit into 1.2 x the time left (`LeisureSystem.cs:506-511`).
  - In a test: few guests in the evening is this rule, not a missing path. `pathprobe` tells the two apart for many
    residents, `trip citizen=<id> to=<building>` for one.
- **What kind:** 20 % a leisure district, else by age and income (`LeisureSystem.cs:902-941`). Tourists: 30 % an attraction first (default).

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

- **A cim compares the whole trip:** walk to the car, drive, park, walk on. Transit is walk, wait, ride, walk. Default costs: `CarPathfind.cs`,
  `PedestrianPathfind.cs`, `TransportPathfind.cs`. Parking costs 10 s plus the fee, a stop 5 s plus the wait and 10 x
  the ticket price as money.
- **The cap:** a trip above 17,000 x priority / 128 finds no path: going home 25,500, work 12,750, shopping and tourist sights 8,500, leisure 4,250 to
  12,750 (`TripPriorityParametersPrefab.cs`, defaults). At a time value of 10 that is 850 s = 4.7 game hours for 8,500.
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
- **All lines of a type share all depots of that type**, wherever they are, when a way exists (`TransportPathfindSetup.cs:89-100`). A line asks for
  one vehicle at a time, every 256 frames, while it has fewer than its target (`TransportLineSystem.cs:220-228`). Vehicles too many leave the line,
  the one with the longest mileage first (`:314-360`).
  - In a test: raising one line can empty another. Look at `warnings` and `free` before you call a line slow. More depots, not more target.
- **What a depot can send:** capacity x efficiency - vehicles out - vehicles in maintenance (`TransportDepotAISystem.cs:240-353`). A vehicle past its
  maintenance distance leaves its line at a stop and goes home (`TransportTrainAISystem.cs:312-315`, `:925-933`), and the line asks for another one.
  With empty depots that one goes to whichever line asks first. That fits the seen loss of one line while another was raised (reasoned, not measured).
- **The interval in the panel counts the target.** With fewer vehicles the real one is interval x target / active: `intervalNowS`.
- **What a waiting cim expects:** the larger of half the interval and the measured average wait at that stop, minus the stop time
  (`PathUtils.cs:1571-1573`). So a stop with a bad past stays unpopular until its average falls, and a new line needs some hours to fill.
- **A line can have all its vehicles and still be too small:** the last lines of `transit` name the queues that its free seats cannot take.
- **Who gives up:** after 5,000 timer units at a stop (about 670 s by the game's own estimate) the person looks for a way without
  transit (`ResidentAISystem.cs:1631-1647`). People waiting for hours are the sign of missing vehicles, not of missing demand.
- **Day and night:** a trip that starts between 05:30 and 21:30 uses lines that run by day, else lines that run by night (`RouteUtils.cs:575-583`). A
  line that switched off has a target of 0.

## Parking

- **A car needs one free place that is long enough**; the search sees the free length of each lane at that time (`PathUtils.cs:1198-1229`). With
  no place near the goal it takes one farther away and the person walks. So full parking shows as long walks before it shows as failed trips.
- **The fee counts as money** x the money part of the parking cost (`:1243-1245`, garages `:1390-1392`). That part is 0 in the class (`CarPathfind.cs:23`),
  so read the asset before you say that a fee moves anybody.
- **Cars of the household stay where they were parked** until that person comes back; at home the game may move one that stands too far away
  (`CitizenBehaviorSystem.cs:568-588`).
  - In a test: a full lot at night means nobody drove home. `parking near=x,z,radius` counts spaces, free places and whose cars
    stand there.

## Services

- **Nothing comes by a timetable.** A building asks when its need passes a limit, for garbage 100 units by default (`GarbageAccumulationSystem.cs:232`,
  `GarbagePrefab.cs:22`). The dispatchers look every 16 frames, each request in its turn; one that finds nobody waits twice as long after each failure
  (`SimulationUtils.cs:170-188`). So after a fix (road, power, a new depot) the old requests can take a while: give it three hours on the clock (255 rounds of
  128 frames at most).
- **Everything runs on efficiency:** staff, power, water, budget and upgrades lower the vehicles a building can send, in the same way as above for
  depots (`BuildingUtils.cs:456-459`). `usable` below `owned` in `transit` is this.
- **The road carries everything:** a building joins the road whose edge lies within 8.4 m of the middle of its front (`RoadConnectionSystem.cs:516`), and
  without a power line or pipe of its own it takes power, water and sewer from that road (`DispatchElectricitySystem.cs:94-114`). One missing
  road gives three complaints.
  - In a test: `why building=<id>` gives the cause, not the complaint: the distance to the nearest road, a cable that is full, a city that makes too little.

## Not verified

- Whether the bonus of an attraction counts against the cost cap of its trip.
- Whether a driver changes the way in a jam, and what a car does when its chosen place was taken meanwhile.
- The shipped assets' values where "default" is written, and the depot's vehicle counts by building.
- How mods change these systems: Tourism Overhaul replaces the tourist spawner, others may replace more.
