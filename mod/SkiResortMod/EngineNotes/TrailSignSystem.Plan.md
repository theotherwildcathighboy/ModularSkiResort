# TrailSignSystem.Plan: the off-thread re-plan of the trail signs

The re-plan runs off the main thread, after the inputs settle, with the obstacles. A city gets one plan per load. The plan is canonical: the same city plans the same way on every load.

## Settle

After a load, the catalog rates the trails one by one. The input hash then moves many times in a few seconds. Each move would re-plan and re-stand the signs.

`TrailSignRules.Settle` waits until the hash held `SettleChecks` checks. It also stops waiting `MaxWaitChecks` checks after the first change. The result is one plan per settled change.

## Load hold

The first plan of a load waits while the catalog's rate warm-up runs (`SkiRunCatalogSystem.ServiceState` is `WarmingUp`). If it did not wait, the ratings of the warm-up would re-plan the trails.

With names on, the plan also waits until the stats system rebuilt once. `RequestRebuild` is called at the first check. Without the hub's lift names and capacities, the boards read "Lift" and a blank wait.

The hold lasts at most `LoadHoldMaxChecks` checks (about 20 s at 60 fps). One `[load]` line says what the plan waited for.

## Worker

- The main thread gathers the inputs into a `PlanJob`. These are the trails with band, grade and name, the lift rows, the line chords and the stations (`StartPlan`). It then schedules the obstacle job.
- When the obstacle job is done (`FinishObstacles`, a later frame), a thread-pool task runs the pure plan on that copy. The plan is `JunctionSignRules.PlanAll`: canonical order, signposts, junctions, `DropReplaced` and `Unsigned`. It then builds the per-trail, per-gantry and per-board keys and the per-trail spot lists.
- The main thread applies the result in the first update after the task finished (`ApplyPlan`): the diff, the re-stands and the log.
- One job runs at a time. A change during a job is planned after it.
- The worker reads only the job's own lists, the trail shapes and the terrain heights. `TrailSystem` builds a new `TrailShape` per change and never writes one it handed out. The terrain heights are the persistent CPU height arrays of `TerrainSystem` (`TerrainHeightData`). They are reallocated only while a map loads. `OnGamePreload` and `OnDestroy` wait for a running job first (`DropPlan`).
- A worker exception reaches the main thread at apply and takes the usual "!!!" path.

## Obstacles

`ObstacleJob` is a Burst job. It reads the static object search tree and the net search tree inside a cell mask. The calls are `AddStaticSearchTreeReader`, `AddNetSearchTreeReader` and `AddCPUHeightReader` (the `TrailMapReliefSystem` idiom).

The mask covers `ObstacleBandM` outside every trail wall along its whole length. It also covers `ObstacleReachM` around every lift station.

- Trees (`BoundsMask.IsTree`): the trunk at the tree position and the crown radius from its bounds.
- Buildings: their footprint (`Transform` and `ObjectGeometryData` bounds, an oriented rectangle).
- Other visible objects (`NormalLayers`, at least 0.4 m tall: snow guns, masts, benches): their bounds.
- Objects whose bounds start more than `OverheadM` above the ground are skipped. Lift chairs and cabins move, so two loads would read different props.
- Net edges (fences, roads, paths): strips of their width along the curve. The power-line class is skipped, so a lift line is no obstacle.
- Overridden (hidden) objects and our own never-saved props (`LivePath`) are skipped.

Since r240 the job's handle goes into `Dependency`. Before, only the search trees and the terrain reader had it. So now another
system's writer of Edge, Curve or Transform waits for the job, and every structural change waits for it too. The registration happens only after OnUpdate.
So the update that schedules the job makes no structural change. It returns before the sign drains and the other checks.
The job can now cost main-thread time once per plan. The next barrier playback that has commands completes it if it still runs
(ModificationBarrier4B right after this system, then 5 and the end barrier). The next update's BeforeOnUpdate completes it at the latest.
That wait is the job's remaining run time, outside the perf meter. It is the price of no race. Not yet measured on the huge city.
