# Resort Planner: index and seams

The Resort Planner is the runs-first planner (`RunsFirstPlanner.md`) and its realizer (`RunsFirstRealizer.md`). The tool runs both in one
scan job. The code names `QuickRuns*` stay. Design, build spec and gates live in the private docs (`docs/research/quickruns-v2/`). This
note is the tracked index. It says where each piece lives and what each task learned.

The first planner (v1, then v2 lift-first, the class `SkiRunAutoPlanner`) was deleted in port round R2-d (plan 7.7). Its compute, its
suites, its host modes and the main-thread fallback setting went. Its types and its height copy stay, because the realizer fills the
types and every reader uses them.

Where the shared pieces live (the planner files hold none of them, so a planner can go without a change to any reader):
- `Systems/PlanContract.cs`: the result and input types (`AutoPlanInput`, `AutoPlanKnobs`, `AutoPlanResult`, `AutoRun`, `AutoJunction`, `AutoCluster`, `AutoObstacle`, the `Auto*` enums).
- `Systems/PlanGeometry.cs`: the pure helpers (`PolygonArea`, `BBox`, ring and point distances, `SeedOf`, `SnapshotRect`, `ObstaclesClear`, `ClearanceOf`, `ScoreBandOf`, station lot half diagonals) and the shared constants (`V1MaxAreaM2`, `DefaultMin*`, `MaxLatticeCells`, `MeanGradeCap`, gaps and clearances, probe slot counts).
- `Systems/SkiRunAutoPlanner.Plan.cs`: the resort plan types (`ResortPlan`, `PlanLift`, `PlanPod`, `PlanPad`, `PlanEdge`, ...). The end of the file holds the last piece of the old class: the static forwarder `SkiRunAutoPlanner.SnapshotRect`. The frozen scorecard probes (`tests/AutoGenBatch/RunsFirstScoreTests.cs`) call it. Other code calls `PlanGeometry.SnapshotRect`.
- `Systems/SkiRunAutoPlanner.Snapshot.cs`: `HeightSnapshot` and `SnapshotSampler`. The tool, the cat track tool and GradeBatch read it.
- The two files keep their old names because many files cite them. A rename is a separate task.

## Runs-first in the tool (port round R2-a)

The tool does not call v2 any more. The scan runs the runs-first planner and the realizer. The v2 files were deleted in round R2-d.

The job:
- `Systems/QuickRunsScanJob.cs` is one scan as a pure job. The tool runs it on a worker (`Task.Run`). The test host runs the same class.
- Step 1 is the refusal ladder. The realizer runs with no plan. A refused region is never planned.
- Step 2 is the plan. The tool keeps the last two plans. The key is the snapshot, the region, the obstacles, the lifts, the access points, the lodge roads, the options and the bare flag.
- Step 3 is the realizer. It makes the `AutoPlanResult` and the `ResortPlan` that all readers use. Their types did not change.
- One cancel token stops both. The planner returns within 250 ms. The job then has no result.
- The progress is the planner progress times 0.85. The realizer gives no progress, so the bar shows 0.925 while it works.
- The job owns its result. The tool publishes it as it is. No later job writes it.

The inputs (`QuickRunsScanJob.InputsFrom`):
- Other areas and unowned tiles are blocked with the clearance of the realizer (`PlanGeometry.ClearanceOf`).
- Existing runs are blocked with the gap of the density.
- Existing cat tracks stay open. A new run can cross them.
- Water is blocked (the wet layer of the snapshot).
- Each existing lift blocks its two stations and a corridor of 10 m on each side of its line. The planner has no fixed lift. The START line says so once.
- The access points go to the planner, but no pass reads them yet.

The knobs:
- The density was never saved: it lived in the tool until the next load.
- The tool always plans with the Normal preset (`RunsFirstOptions.ForDensity`), the scored default. The player picks the size with the plans
  to pick from (below). The host can still scan with Sparse and Dense.
- Sparse lowers the line cap and the serve cap and turns the fill off. Dense raises both caps. The host measured them (`rf-scan`).
  On the field test 5 regions, Sparse gives 23 % fewer runs and Dense 9 % more. On the owner set, Dense gives fewer runs than Normal.
  The options have no stronger lever for Dense. The line spacing is a planner constant.
- Memory: the live set of one scan at 9 km2 is 28 MB (Normal) to 72 MB (Dense), under the bound of 80 MB (`RF_SCAN_LIVE=1`).
- Kinds is read by the realizer only. A change uses the cached plan and runs the realizer again.
- The lift toggles work as before. `QuickRunsPlanRules.MaxLifts` is 15.

## Plans to pick from

A scan makes one plan. `Systems/PlanChoiceRules.cs` takes up to three sizes out of it: First, Growing and Whole. The scan job does this on
its worker, after the realizer. So a pick plans nothing and needs no second scan.

- First: one lift that starts in the valley, with up to 4 trails. The easiest trails come first.
- Growing: 2 to 4 lifts, at most 0.45 of the price of the whole and at most half of its trails.
- Whole: all lifts and all trails. It is always the last entry.
- A size stays out when it hardly differs from the next one. It needs more lifts, 1.4 times the price and 1.25 times the trails.
  A small region then gives two plans or one. With one plan the hub shows no cards.
- Each larger plan holds all of the smaller one. So a player can build First and later scan for more.
- A part must stand on its own. Its lifts are reached from a base, on lifts and trails of the part. A trail that goes on as another trail
  takes that trail along. A trail whose only way on is a lift outside the part stays out. A lift keeps a way home when the whole plan has one.
  An experts-only lift is a normal choice.
- A lift that the build queue leaves to the player counts as 1.6 times its price (`WaitsFactor`). `Waits` counts those lifts, and the card
  says it in one line.
- `QuickRunsRules.TrailOf` gives the trail of a planned run. A run shorter than `TrailRules.MinLengthM` has none. It is never built, so no count and no price holds it.
- No T-bar is proposed. The parts hold only lifts of the scan's own plan.
- A lift that no guest could reach is in no part, not in Whole either (`RoadFed`, `Net.Reach`). The skiers' own rule decides: a lodge feeds
  a base within its 1,500 m walk when no other lift is more than 150 m nearer. `AutoPlanInput.LodgeRoads` holds the points of the ordinary
  roads. A highway is none, as no lodge can stand on it. A standing lift or trail that ends at the base brings its skiers too. From the fed
  lifts the rule follows the plan's graph. The scan still plans the lift, it stays on the map in gray, and a click adds it.
- The rule does nothing when no road is known or no lift of the plan is fed: then the road is still to come.

`QuickRunsToolSystem.Choices.cs` sets the switches of the picked plan (`PlanChoiceRules.Toggles`). They are the switches a click sets, so
Build and Build lifts work as before. `m_KeepIds` holds the runs that stay on although their lift is off. The rest of the plan stays on the
map in the look of a left-out trail.

- A scan starts with Growing, or with Whole when there is no Growing. `m_Want` is the size the player picked, `m_Size` the one this scan shows.
- `PlanChoiceRules.Changes.cs` keeps what the player switched since the pick (`PlanChanges`), by lift key and run id. Each scan of the region
  sets the switches from the picked plan and these changes. So a Features change, a changed map and an Undo keep them.
- A pick drops the changes. `ChoiceEdited` tells the hub, and a line under the cards says it before the pick.
- A moved corner drops the changes and keeps the size. Cleared corners, a closed tool and a load drop both. The close for the lift build keeps both.
- A lift that goes on brings the lifts that lead to it (`WayTo`, the cheapest way), its trails, their ways on and one way home.
- A lift that goes off takes along the lifts only it leads to, and the links nobody reaches. A trail of it stays when another trail goes on as that trail.
- A click on one trail moves nothing else. Such a click can leave an open end. The warning DeadEnd then says so.
- `PlanChoiceRules.Warnings` gives the warnings of the lifts and trails that are on. What the slope or the region does not give stays as the scan says it.
- The price of a plan is its lifts plus the fees of its trails, as Build takes them (`PlanFees`).
- `PlanChoiceMap.cs` writes the small map of each plan as 8 SVG path texts in a box of 320 x 200. North is up. The trails are thinned to a few
  points, so a plan of 9 km2 sends about 5 KB.
- Cost: 0.4 to 8 ms on the worker beside a scan of 2 to 7 s (11 regions, desktop). The `[cost] plans to pick from` line gives it per scan.
- The host mode `rf-choices <out html> [regions file]` prints the plans and draws their maps. `tests/AutoGenBatch/ChoiceTests.cs` checks them.

## Trail ends that skiers pass
A planned run may end up to 39 m from the line of the trail it joins (`ContactM`). Skiers go on to a trail only within half its width plus
12 m, and `PlannerTrailRules.SnapEnds` reaches half the width plus 4 m. In between, a trail was a dead end. `PlannerTrailRules.JoinEnds`
runs after the snap. It tests each planned end with `SkiLinkRules.Passes`, the reaches of the run graph for one end. It bends an end that
fails onto a trail its corridor touches, as Connect does. It tries the three nearest trails and keeps a join only when skiers pass then.
It never bends an end over blocked ground, and never moves a trail that stands. The `QuickRuns [trails]` line counts the joined and the
loose ends. Tests: TrailBatch TB-LS (52 trails of a city), AutoGenBatch `LooseGate` (a first build and one beside it).

Build order: cat tracks, then pistes, then lifts. Every run is built as a spine trail through TrailSystem (QuickRunsToolSystem.Trails.cs).
The planner's cat tracks are not graded.
`TrailChunkRuns` (6) is the count of trails queued per frame. To measure it, build a full plan with Measurement diagnostics on.
Read the `[probe] build summary` line. It gives the worst chunk in ms and the frames. Raise the constant while the worst chunk stays under one long frame (about 50 ms).

The proof (Measurement diagnostics on):
- `[probe] runs-first` gives the plan hash, the result hash, the options and inputs prints, the planner ms per pass, the realizer ms per stage and the total.
- The dev trigger `skiResortDev.quickRuns` takes `scan <region> [bare]` and `dump [stem]` (`Systems/QuickRunsDevUISystem.cs`).
- `scan ft5-r1 bare` must give the plan hash of the golden line of ft5-r1.
- `dump` writes the exact input to `Logs/SkiResortMod.<stem>.rfscan`. The host mode `rf-replay <file>` runs it again and prints MATCH or DIFF.
- `[probe] runs-first prints` gives a 64-bit print of the plan state after each planner pass and each realizer stage (`RunsFirstPrint`).
  The line shows the low 32 bits. A version 2 dump holds the full prints and the game's own plan.
  `rf-replay` then prints game against host per pass and names the FIRST pass that differs.
  For that pass it gives each part (grid, flow, lines, lifts, runs, connectors, links) and the first element that differs.
  It also names the first plan element that differs.
- The host mode `rf-game-plans <dir> [bound]` replaces bit equality between the game and the host.
  Each game plan must pass the host's HARD plan checks. The mean v7 score of game minus host must be at or over the bound (default -3.0).
- `RF_TIES=reverse|sorts|queue` (host only) reverses the tie order of the planner's sorts and queue (`RunsFirstPlanner.Order.cs`). It shows which ties decide a plan. They are deterministic (the list index breaks them), so they cannot cause a runtime difference by themselves.
- The host mode `rf-scan <out>` scans the field test regions at the three densities. It prints runs, lifts, km, score, time and memory.

## Test host (tests/AutoGenBatch)

- `Heightmap.cs`: the 16-bit gray PNG reader and the window snapshot (`HeightmapTests`).
- `V2Fixtures.cs`: the region set (synthetic Alpine, Benched and Steep, the real fixtures) and the fixture checks (the field-test 3 regions, the Steep and Benched shape).
- `V2Metrics.cs`: the plan gate metrics as pure functions over `AutoPlanResult` + `ResortPlan` (B-1, the S, F and H gates, the dead-end recount). `V2MetricsTests` checks them on hand-made plans. The v2 run gates (P-1 to P-4, D-1) were deleted with v2.
- `Terrain.cs`: the synthetic terrains.

**Fixtures** live outside git in `%SKI_FIXTURES%` or `%LOCALAPPDATA%\ModularSkiResort\fixtures\<Name>\` (11: Mountain Village, Okemo,
JacksonHole, Whistler, Snowbird, Zermatt, Chamonix, Fjords, Highlands, Delta, Plains). A script copies them from the research archive:
`docs/research/quickruns-v2/scripts/fixtures-copy.cjs` (size + SHA-256, idempotent. Rebuild commands and attributions are in
`fixtures-build.md`, same folder). A missing fixture is one `SKIP`, never a FAIL. `Heightmap.Snapshot` returns the same window
`SnapshotRect` asks for. It flips the rows to the game's south-up lattice, leaves `Terrain.Scale` / `Offset` unchanged, and puts the sidecar offset in
`Offset.y`. The loader reads the two Mountain Village field corner heights 2143.82 / 1240.20 m (log 2144.0 / 1240.4).

## Player text

The v2 task A0 added every key (LocaleEN, the hubText.ts mirror, `locale/en-US.json`). Round R2-b removed the keys of the four hidden knobs (Lifts, Mix, Shuffle, Way home). Hub: `SkiResort.Hub.QUICK_LIFTS_AUTO / LIFTS_N / LIFTS_TIP /
HOME_AUTO / HOME_GREEN / HOME_BLUE / HOME_TIP / POD_TIP / LIFT_TIP`. Tooltip (also mirrored for the hub): `SkiResort.Tooltip.QUICK_VERDICT[Green|Blue|Black|DoubleBlack|Download]`,
`QUICK_CLASS[<TerrainBand name>]`, `QUICK_PLAN_LINE`, `QUICK_MIX_HONEST`, `QUICK_POD_LINE`, `QUICK_LIFT_LINE` (`QUICK_PROPOSAL_NOTE` was deleted in DECISIONS 648),
`QUICK_AROUND_LIFT`, `QUICK_WARN[NoLiftSite|Download|DeadEnd]`. Labels: `SkiResort.Label.PLAN_LIFT`, `PLAN_POD`. `{TYPE}` is the existing
`SkiResort.Hub.LIFT_TYPE[<type id>]`.

## Hub, overlay and tooltips

### A7 hub + tooltips (v2, still the hub's frame)
Files:
- `QuickRunsToolSystem.cs` (header, knobs, input pick)
- NEW `QuickRunsToolSystem.Plan.cs` (toggles, picks, plan around)
- NEW pure `QuickRunsPlanRules.cs` (linked into AutoGenBatch, tests in `QuickRunsTests.cs`)
- `QuickRunsTooltipSystem.cs`
- `SkiResortHubUISystem.QuickRuns.cs`
- `bindings.ts`
- `QuickRunsControls.tsx`
- small additions to `hub.module.scss`, `hubText.ts`
- `LocaleEN.cs` (three keys)
- `Scan.cs` (one test in `RefreshEnabled`)
- harness scenario + SHOTS

Details: `QuickRunsToolSystem.md` (Resort Planner hub side), `QuickRunsControls.tsx.md`, `SkiResortHubUISystem.md`.
- The hub shows plan data only for a preview. It reads `ResortPlan` Pods / Lifts / RunPod / RunLift / Site / MountainMix / RunKm /
  DeadEnds as the types define them. The realizer fills them (`RunsFirstRealizer.md`).

### R2-b hub, overlay, labels and tooltips (runs-first plans)
Files: `SkiResortHubUISystem.QuickRuns.cs`, `QuickRunsToolSystem.Draw.cs`, `ResortPlanLabelSystem.cs`, `QuickRunsTooltipSystem.cs`,
`QuickRunsHotkeySystem.cs` (a comment), `LocaleEN.cs`, `bindings.ts`, `QuickRunsControls.tsx`, `hubText.ts`, the harness scenarios.
Details: `QuickRunsControls.tsx.md`, `SkiResortHubUISystem.md` (contract 42), `QuickRunsToolSystem.md` (Overlay, Tooltip).
- The counts are pistes only and the cat tracks have their own. `QuickTotals` counts a cat track as green, so the hub and the tooltip count again (`QuickRunsShown`).
- Labels: "P2" in the band's color for a lift group and "Other trails" for the last group. The ring is 80 m wide, so longer text is too small to read. Since r41 a lift label says "reaches 1 trail" or "reaches 3 trails" and draws over the plan lines. "Cat track" marks the longest tracks. They are at least 150 m long. There are at most 24.
  A plan holds at most 15 lifts, 16 groups and 24 track labels. The cap of 64 labels is not reached. If it is, one WARN line says so.
- Caps found and changed:
  - Overlay pieces: 4096 became 12288, plus thinning of rings and a WARN line. Before, the first runs that filled the budget drew and the rest vanished.
  - Plan marks: half of the pieces, now with a WARN line. A plan needs about 450.
  - Labels: 64 stays. One WARN line replaces the silent drop (it was only counted under Measurement diagnostics).
- `ResortPlanMarksSystem` (the marks outside the planner) has no cap and draws a chord per unbuilt row, so 15 rows need no change.
- Existing lifts as blocked ground: the tool logs it (`[scan]`). The hub does not show a notice. The tool does not expose the count.
- Unserved areas (`AutoRun.Unserved`) are not shown yet. The overlay draws them like the others.
