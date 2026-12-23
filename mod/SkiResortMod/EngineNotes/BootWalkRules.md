# BootWalkRules: the pure rules of the visible boot walk

The arrival intercept takes a day skier in at its lodge. The skier then walks visibly in ski boots, skis on the shoulder. The walk goes from
the lodge door to the corral of its lift, on a ski carrier (SkiSkierCarrierA kind 6, PhaseWalk in `SkiCarrierSystem.BootWalk.cs`). The skier
joins the line there (TakeIntoLine). The same walk runs the other way at the day's end. It goes from the corral to the lodge door, then the
hidden rest and the release at the lodge follow. It also runs to a lunch at a base lodge (corral to lodge door) and back. There is no vanilla
pathfinding and there are no player paths: the route is ours.

## Timing and caps

- The walk is shown only when it ends no later than `MaxLateShare` x the hidden walk it replaces. The hidden part before the door absorbs a
  shorter route (`InsideFrames`). A path that came out shorter is walked slower (`PaceFor`, down to `MinWalkMps`). It is refused when it
  would end past `MaxLateShare` (`EndsBy`). So the arrival stays within 5 % late.
- At most `MaxWalkers` walk carriers exist at once. At most `WalkStartsPerPass` walks start per line pass. A route is no longer than
  `MaxVisibleWalkM`. No walk starts when its route lies farther than `CullM` from the camera (vanilla draws walkers out to about 540 m).
  Everything past a cap is the hidden walk: nothing is lost, only not drawn.

## Route planning

- The route is a straight or gently bent line over the terrain. It keeps clear of building footprints, lift towers and water (`PlanRoute`).
- A lodge lot is walkable ground (forecourt, plaza). The obstacle is the building itself (its meshes in plan, `FootprintFromBounds`). The
  door sits on the building, not on the lot edge.
- The planner also turns at an obstacle's corner (`CornerWaypoints`), not only on the fixed offset grid. A short walk may detour
  `DetourAllowanceM` more than `MaxDetourShare` allows (`DetourCapM`). The way home (`HomeGate`) names every refusal. None is silent.
- Turns are gentle: at most `MaxTurnDeg`. When that finds no way and no road crossing helps, `SharpPlan` goes around the corners once more
  with turns up to `SharpTurnDeg`. A lift base close to its lodge needs that: it stands across the way to its own line.
- Roads are obstacles with a crossing allowance. `WalkRoad` holds a road edge's centerline pieces, the roadway half width and the
  sidewalks' middle.
- A leg never runs along or inside a roadway. It crosses one only within `CrossSkewDeg` of a right angle, with both ends outside
  (`LegRoadsOk`).
- `CrossingPlan` crosses square from sidewalk to sidewalk (the curb points). It uses a vanilla crosswalk (`WalkCrossing`) when that is at
  most `CrosswalkPreferM` longer. A highway (Curb 0) is never crossed.
- Starts per door and lane are `StartGapS` apart. A later walker waits at the door (`StartDelayFrames`, `StartS` below 0). The lane grows
  over `LaneTaperInM`, so a party fans out side by side at once.
- The carries turn the top sheet outward (the base is fixed black). `HomeExit` names a day rider's exit path (the home walk's counters).

## Step budget (LegMemo)

- `PlanRoute` takes a `LegMemo`. It keeps every leg verdict of one build by its exact end points. So a leg the search meets again is
  computed once. Such legs are start to corner i (for every j of the corner pairs) and corner j to end (for every i).
  The crossing search's corner sub-routes meet the same legs. The pair loops test the kept end legs before the middle leg.
- The memo also holds a step budget. Past it, a leg is not computed and the plan of that step is thrown away (`LegMemo.OutOfBudget`). The
  next step plans again from the start with every verdict kept. So a long search spreads over frames and ends with the same route as one
  uninterrupted plan. Each step computes at least one leg, so the search always ends.
- A step stops before its budget, not after. A leg starts only when the build's longest leg so far still fits before the step's end
  (`UnitFits`, `LegMemo.LongestLegTicks`). Once a step ran out, the search stops enumerating (no lookups, no geometry), because the plan is
  thrown away anyway.
- Each step plans again over the kept verdicts before it meets a new leg (the replay, `LegMemo.ReplayTicks`). The carrier system counts it
  when it decides whether a step still fits.
