# SkiCoachSystem: the depots' visual coach

**No coach drives while `SkiDepotRules.DepotTakesGuests` is off.** `SkiDaySystem.CopyDepots` is then empty, and the system deletes the coaches
that an older save holds. The rest of this page says what the code does when the switch is on.

Citations: `tools/decompile/1.6.2f1/`. Research and rejected options: docs/research/ski-bus-visual-2026-10-31.md.

Each working depot (`SkiBusRules.IsBilled`, plus a far end, below) gets one `Bus01` with `PublicTransportFlags.DummyTraffic`. The bus
has real lanes, lights and road wear. It has no passengers, line, depot trip or city bill. The bus is a visual only. Guests, tickets and the
bill never read it.

## The end of the line

T153 (r70): `SkiBusRules.CoachEnd` picks the far end. It starts from the depot's `DepotView.HillLodge`, the lodge that the guests and
the bill use.

1. The hill lodge has `Building.m_RoadEdge`: the hill lodge is the end.
2. Else the end is the public road edge whose middle is nearest the hill lodge, within `CoachRoadRadiusM` (400 m straight xz). The log
   calls it "road near <lodge>".
3. Else (no road within 400 m) the rule before T153 applies: `DepotView.CoachLodge`, the nearest passing hill lodge with a road, even km away.
4. Else the depot has no coach. The depot still works.

The road search (`SkiCoachSystem.NearestRoadEdge`):

- It reads the net search tree (`Game.Net.SearchSystem`) after its writers complete. This is the SkiHazardSystem.Roads idiom.
- It keeps an edge with `Road` and no `Owner` (not a building's own net). The edge is not Temp, not Deleted and not a tunnel
  (`Game.Net.Elevation` below 0 at both ends).
- The edge needs a car lane that the coach can take. `CarLaneData.m_RoadTypes` has Car. `m_MaxSize` is at least the bus's
  `CarData.m_SizeClass` (the bus line check, RouteToolSystem.cs:408, 1.7.0f1). The lane is not `Forbidden` and not `Highway`.
- The depot's own road edge is left out. So a hill lodge beside the depot never makes a coach that turns at its own door.
- The edge entity is the target. The pathfinder takes every sublane of the edge at curve position 0.5 (PathfindTargetSeeker.cs:954-974
  `AddSubLaneTargets`). `FindTargets` gets there through the edge's `SubLane` buffer (:438-449, 1.7.0f1). So the coach stops at the
  middle of the edge, and the distance is measured to that middle.
- The turnaround there is the same as at a lodge: the job turns the target on `EndOfPath`.

Cache and log:

- The choice is cached per depot (`m_EndOf`). A new search runs when the hill lodge, its road or the fallback lodge changes. It also runs when
  the road edge is gone, and every `RoadEndRefreshFrames` (16384), for a nearer new road.
- A changed end writes one `Coach [end]` line. Each `Coach [spawn]` line names the end too. The forms:
  "lodge L (the hill lodge, it has a road)". "road E near lodge L, N m from it". "lodge L2 (the hill lodge L has no road ...)".
  "none (...)".
- A coach can restart after a missed turnaround. It starts from its last target only when that target is a lodge. An edge has no
  Transform for the spawn, so a road end restarts at the depot.
- The coach stays visual. Guests and the bill never read the end.
- ResortBatch "bus coach end" proves `CoachEnd`. The edge search is main-thread code. A bridge pass must check it in game (unverified).

## The turnaround (anchor and interval are load-bearing)

Vanilla deletes a dummy at its path end. `VehicleUtils.PathEndReached` needs `EndOfPath | EndReached` (`VehicleUtils.cs:134-137`). The delete
is at `TransportCarAISystem.cs:366-397`. The AI runs on interval 16, offset 1 (`:1634-1642`), every vehicle every tick. The order in the
phase is:

1. `CarNavigationSystem` (`SystemOrder.cs:311`)
2. this system
3. the AI (`:317`)

`UpdateBefore` with the same interval inherits the offset (`UpdateSystem.cs:431-436`). `Coach [armed]` prints the frame's value, which must be 1.

The system reads the vehicles in a Burst job on the system's `Dependency`. The job runs after that frame's navigation and before the AI. On the
main thread, a read of `CarCurrentLane` waits for navigation. A measurement showed 2 ms per rendered frame at 3x in a city of 355,000
(docs/research/field/2026-11-01/PERF-BIG-CITY.md). The spawns read the job's list of coaches on the next tick. So the first tick after a load
spawns nothing, and a saved coach gets no twin. `Coach [cost]` logs once per load.

When the current lane has `EndOfPath`, the system does these steps in the same frame:

1. Set the target to the other end with `VehicleUtils.SetTarget` (Obsolete).
2. Clear `EndOfPath`.

The AI then skips the delete. `RequireNewPath` (`:480`) calls `FindNewPath`. This keeps one entity, with no pop. `SetupPathfind` clears the
same flag (`VehicleUtils.cs:228`).

The normal path respawns a coach that was removed anyway (road cut `:352-363`, or a missed turnaround). The respawn starts from the target the
coach last had, so it reads as a stop. `Coach [spawn]` carries the turnaround count. If spawns grow while turnarounds do not, the window is
being missed.

## Spawn

Vanilla never makes a vehicle before its path (`RandomTrafficDispatchSystem.cs:223-310`). A probe entity (`PathInformation` + `PathElement` +
`LivePath`) gets the answer. `PathfindJobs.cs:1237-1266` writes the buffer, clears `Pending` and sets `m_Origin` (null = no road). Then the
system adds the components of `TransportVehicleSelectData.cs:168-177` plus `TrafficSpawnerAISystem.cs:368-397` through `EndFrameBarrier`. It
adds `Game.Routes.Color` for the color (`TransportCarAISystem.cs:1101-1104`).

## Save

The saver's query excludes `LivePath` (`SerializerSystem.cs:171-209`). So the game does not write a probe that is alive at save time (no save
row). A load does not clear a probe either. `ClearSystem` destroys only entities with one of its listed components, `PrefabRef` among them
(`ClearSystem.cs:23-51`), and a probe has none. So OnGamePreload destroys every pending probe
(`Coach [probe] N pending road probe(s) destroyed before the load`). The bus itself saves like a vanilla dummy (it has `PrefabRef`). The system finds it again by `Owner` -> depot prefab. The
system removes a dummy bus whose owner no longer exists.

## Failure modes, all silent to the player and logged

- `Coach [off]`: prefab missing. This session has no coach.
- `Coach [no road]`: the probe failed. It retries every 16384 frames.
- `Coach [probe]`: no answer in 2048 frames. The system retries.
- An empty depot list holds for 32 ticks before the system removes coaches. The list is empty after a load until the first ski-day pass.
