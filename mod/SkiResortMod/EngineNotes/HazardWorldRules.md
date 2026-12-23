# HazardWorldRules: avalanches in the world

The rules the pure file HazardWorldRules.cs implements (daytime slides that hurt skiers, debris on roads, tracks, paths, forest anchor, resort cut off).

```
  Daytime    a trail may roll for a DAYTIME slide only when ALL hold: "Mountain hazards", "Avalanches" and "Avalanches can injure people"
             on, the city's Natural disasters on, the trail NOT covered by patrol (a patrolled trail never slides by day), the trail
             open (no player Close, no hazard reason), no debris on it, a lift hour (09:00 up to 16:30, the passes at 09:00..16:00),
             danger H >= SlideFrom 0.40. An open uncovered trail has H under CloseAt 0.50 (the risk closure), so the band is
             0.40..0.50. Chance per hourly pass: DayHourShare x (H - 0.40) / 0.60 x SkierWeight. SkierWeight = 1 + 0.5 x the skiers on
             or above the start zone (at most 4 counted: x3): a skier on the slab is the common real trigger, a natural release stays
             possible with nobody on it (x1). Dice: Fmix32(hash(top x cm, top z cm, day key,
             hour)) with its own salt: saved facts only, so a reload in the same hour rolls the same answer (a slide that happened
             left debris: the Debris gate). The early-morning slides (HazardSlideRules, 05:00-07:00) are unchanged.
             Option "Avalanches can injure people" off = no daytime slide at all (not a harmless one): a slide through a run full of
             skiers that hurts nobody would read false, and off is then today's build bit for bit (the HZ-OFF rule).
  Custody    the daytime slide never fires into a building with a rider of ours at it or a lift with riders on its carriers (the
             day occupancy, minus the skiers on the trail: they are the ones it catches). Otherwise the hour passes (no wait: the
             next hour has its own dice).
  Caught     skiers whose ski carrier stands inside the corridor (the runout widened by its half width), nearest the center line
             first (ties by the skier key), at most CatchCap: 2 without an active patrol building in the ski area, 1 with one (the
             patrol digs the others out). Each goes to CatchHost: the patrol building when one is active (the patrol brings them in),
             else the bottom lift's base station; with neither the skier is not caught (never a release mid-slope).
  Injure     the custody core (SkiRiderSystem) releases the rider at that host's walk lanes, then a LATER frame adds vanilla's
             AddHealthProblem event (Injured | RequireTransport) once the creature sits in no vehicle and in no custody table
             (InjureStep). Vanilla's walker waits, the ambulance drives to its road edge, the hospital cures.
  Roads      a road edge whose curve samples lie in the corridor gets debris: its car lanes' LaneCondition wear goes to DebrisWear (10:
             vanilla's cap, cars -50 %, VehicleUtils.ModifyDriveSpeed 1.7.0f1 :644-648). Spared: a tunnel (Elevation < 0 on both ends
             AND the composition's Tunnel flag, NetPollutionSystem.cs:165), and an edge whose every hit sample lies under a snow shed
             (a shed net edge's band, SnowShedRules.UnderShed, within BandDyM of the shed's own height), or that is a bridge (i.e.
             every hit sample not under a shed lies more than ClearanceM over the terrain under it: the slide runs under; 5 m, 12 for size 4, 22 for size 5). Cleared: the highest car-lane wear under ClearedWear 2.5 (no
             slowdown left; a vanilla plow or road crew did it, NetDeteriorationSystem files the request above wear 1.0). Fallback:
             RoadFallbackHours after the slide the resort's crew puts the wear back (the city has no road service that came). Memory
             only: after a load the wear is vanilla wear.
  Tracks     a train or tram edge in the corridor (same samples, tunnel, shed and
             bridge tests), and the tram lanes of a road edge that gets debris: each edge track lane's TrackLane.m_SpeedLimit goes to
             TrackDebrisFactor (half) of the composition's speed (TrackComposition, or RoadComposition for a tram road). Trains never
             read lane wear (TrainLaneSpeedIterator.cs:14-44, VehicleUtils.cs:708-717), so the speed limit is the lever. No Updated, no
             PathfindUpdated: no reroute, no line warning, no train stuck. Vanilla has no track crew: the resort's crew puts the
             speed back after RoadFallbackHours (memory timer, TrackRestore). TrackLane is SAVED by vanilla (Game.Net/TrackLane.cs:
             6-36): a load sweep puts every edge track lane at exactly half its composition speed back to full (TrackSweep).
  Paths      a pedestrian path edge in the corridor: no simulation effect (no vanilla lever slows walkers; OnWater would strand
             them). Its debris is the slide's own deposit look on the corridor; the edge is only logged and counted.
  Forest     dense trees in and around the start zone anchor the snow pack: the trail's danger H reads terrain T x AnchorFactor. Zone:
             the start zone segment (SteepFromM..SteepToM on the spine) widened by the trail's half width + AnchorEdgeM 10 m. Trees per
             hectare in it: up to 28 (open glade) no anchor, 100 (forest) and more the full AnchorMax 0.6 (T x 0.4), linear between. A
             trail cut through forest has an empty middle: its zone reads thin and loses most of the anchor. Memory only: counted at
             each facts rebuild and once a game day (SkiHazardSystem.Forest.cs), never saved.
  Cut off    a ski area is cut off while debris lies on its Welcome Sign's road edge or on a base station's road edge
             (Building.m_RoadEdge): no new ski days start there (SkiDayRules.AreaState.CutOff) until that edge is cleared.
```
