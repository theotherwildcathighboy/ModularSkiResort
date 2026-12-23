# SkiCarrierSystem.BootWalk: the visible boot walk on a ski carrier

Pure rules: `BootWalkRules.cs`. The custody side is `SkiRiderSystem.BootWalk.cs`.

## Route

- `BootRoute` is planned per (lodge, base station) once, and kept `RouteKeepFrames` or until the lift list changes.
- It runs from the lodge door (`BootWalkRules.DoorPoint` on its lot toward the corral) to the corral point behind the line. That point is
  `ApproachLocal` in the frame of the line anchor, pushed back out of the lot of the station.
- It goes around buildings (their meshes, see `BuildingOf`) and node-owned towers
  (`ObjectGeometryData`, `TowerMinHeightM` and up). It never goes over water (`WaterUtils.SampleDepth` over `WetDepthM`) or a grade over
  `MaxGrade`. The route is straight or goes through one or two waypoints (`BootWalkRules.PlanRoute`).
- The obstacles and the lodge door are the buildings themselves, not their lots, because a lot is walkable ground. `BuildingOf` takes the
  prefab meshes in plan, with decals left out. It takes the lot only when a prefab has no mesh.
- A refused pair writes one `Mod.log` line per load that names its reason and the obstacle (`LogRefusedRoute`). "0 walks" is never silent.
- The roads around the line go to the planner. `CollectRouteRoads` collects the `Game.Net` road edges from the net search tree, their
  sidewalks from their walk sub-lanes, and the marked crosswalks of their nodes. The planner crosses the roads square or on a crosswalk
  (`BootWalkRules.CrossingPlan`).
- Starts from one door (the lodge to the line, the base home or to lunch) on one lane are `StartGapS` apart (`m_LaneStarts`, memory only). A later
  walker stands at the door with S below 0 (no walk clip) until its turn.

## Build in steps

- A build runs in steps (`StepRoute`), with at most `BootWalkRules.RouteStepMs` of route work per simulation frame. The rest goes in later
  frames. The asks meanwhile get the stale route of the same lift list, or none. `AdvanceRoute` in `OnUpdate` moves the build on.
- One build is under way at a time. It collects and plans into scratch (`m_PendingRoute`), and its route is copied in only at its end.
- The obstacle candidates come from a Burst job over the static search tree, in the order of the tree. This is `RouteCandidatesJob`. It
  takes buildings and tall node-owned objects only, so the trees and props never reach managed code.
- The plan keeps its leg verdicts (`BootWalkRules.LegMemo`), so a plan cut by the time of the step goes on in the next step. The cost line
  splits the route time: collect, waits, plan, steps.
- A later unit of a step starts only when its last measured cost still fits before the end of the step (`BootWalkRules.UnitFits`,
  `StageTicks`). The roads come after the obstacles, and the plan comes after the roads. The cost of the plan is its setup (the water wait),
  its replay over the kept verdicts and the longest leg of the build. Only the first unit of a frame runs whatever it costs, so the build
  always moves on.
- Main thread, except the `MoveJob` branch and `RouteCandidatesJob` (run on the main thread).

## Walk

- Caps: `BootWalkRules.MaxWalkers` at once, `WalkStartsPerPass` per frame, `CullM` from the camera. A refusal is the hidden walk.
- `PhaseWalk`: the carrier moves `s += dt x WalkMps` along the `WalkPath`, upright, on the terrain. The `WalkPath` is the route plus the
  last leg to the tail of the line. The gear rides in the carry pose (skis on the shoulder, a board under the arm), with no poles.
- The rider stands (`RidePassengerAnimation` Standing). The `WalkJob` of `SkiRiderComposeSystem` plays the walk clip of the style at the
  walked distance.

## End and load

- To the line: `WalkIntoLine` (`TakeIntoLine`), else released at the base. Home: hidden at the door until `HomeAt`, then `WalkHomeDone` (the
  release at the lodge). The target station or lodge gone: released (at the lodge, else the nearest lane).
- A start that fails after the handover releases the guest at the lift base (`ReleaseHanded`) and answers `Lost`. The caller is then done
  with it.
- To lunch: the path of a walk home. At the door `LunchWalkDone` takes the guest at once, so nobody waits hidden on the carrier. It also takes
  the guest when the lodge or the lift base is gone. Delete all releases it at the lift base.
- Load: a kind-6 carrier whose rider stands (Standing: skiers squat or glide) and whose `m_Host` is no run is a walker (`AdoptWalker`). With
  `m_Host` a known base, it goes to its line. The walk resumes along the route it stands
  on (`ResumeLeg`, within `ResumeWithinM`): the route of its own lodge, else that of a lunch lodge of this lift. On none it joins the line at
  once, because the way to a route farther off is not checked for buildings. The lunch lodges may not be known yet right after a load.
  Otherwise it goes home (released at the lodge
  now).
