# QuickRunsToolSystem: the Quick runs tool (scan, preview, batch build, refund, tree filler)

Experimental. A prefab-less `ToolBaseSystem` on the skeleton of the cat track tool. It has point editing (`GradeEdit`),
an overlay, a mouse tooltip, emit -> Temp -> Apply for the tree filler, and one hotkey system. The planner and its realizer are pure
(`RunsFirstPlanner.md`, `RunsFirstRealizer.md`, index `ResortPlanner.md`). This tool feeds them a snapshot and builds the result
as spine trails through TrailSystem. Files:

- `QuickRunsToolSystem.cs` (lifecycle, input, knobs, `HubSet`), `.Scan.cs`, `.Build.cs`, `.Trails.cs`, `.Trees.cs`, `.Draw.cs`
- `QuickRunsRules.cs` (pure, AutoGenBatch QuickRunsTests)
- `RunAreaEmit.cs` (shared: ring reads and terrain heights)
- `QuickRunsHotkeySystem.cs`
- `QuickRunsTooltipSystem.cs`
- The hub side in `SkiResortHubUISystem.QuickRuns.cs` (SkiResortHubUISystem.md)

## Off switch and gating
- The setting `QuickRunsEnabled` ("Resort Planner", Options > Modular Ski Resort > Runs) is ON by default. `OptionOn` reads it and falls back to `DefaultQuickRunsEnabled` (true)
  when Mod.Settings is null. A player who never stored a value gets the new default. When the setting is off:
  - `TryActivate` refuses and logs.
  - The hotkey is inert.
  - The hub chip stays visible but disabled with `SkiResort.Hub.QUICK_REASON[Off]` ("Resort Planner is off. Its switch is in Options > Modular Ski Resort > Runs."). The hotkey path only logs the same hint.

  Turning it off while the tool is open closes the tool on its next frame.
- `UnavailableReasonKey`: Off, then Disabled (an exception, until the next load), then NotArmed (no city loaded, run prefabs not
  resolved). Null = available.
- Phases: Region -> Scanning -> Preview -> Emitted (-> Retry -> Emitted) -> Region. Right click steps back one thing at a
  time (drag, scan, preview, a corner edit, all corners, close). It never steps back a built batch or planted trees.

## Scan
- `TakeSnapshot` copies the texel rectangle of the region from the CPU heightmap (`heights[z * resolution.x + x]`, texel k at world
  `k / scale - offset`) plus a wet layer (water depth over 0.1 m) into one reused `HeightSnapshot`. `CollectObstacles` reads every
  live area. Our runs -> ExistingRun / CatTrack. Any other Surface -> Surface. A MapTile with `Game.Common.Native` -> Unowned
  (ValidationHelpers.cs:555-582).
- Double buffer: two `HeightSnapshot`s (`m_SnapBuf`). `TakeSnapshot` always writes the one the planner does NOT hold
  (`m_PlannerSnap`, set at each launch). `m_Snap` = the latest taken (Draw, Trees, the probes and `WorldUnchanged` read it). The code
  never rewrites the buffer of a running worker. `CollectObstacles` builds a fresh
  list per call for the same reason. Each scan gets a fresh `AutoPlanInput` (`m_Input` = the last launched one).
- The tool sets `Mode = Resort` (the runs-first planner is the only planner).
- `BeginScan` adds the plan context before the launch (main thread, `CollectPlanContext`, measured as `m_ContextMs`): existing lifts,
  access points, the tree line (Worker section). Then the scan job runs (Worker section). The tooltip and the hub show the job's
  progress.
- Every reader takes `m_Published` (Build, Draw, Trees' run holes, toggles, warnings, hover, `HasPreview`, the hub's `Result`): the result of the last collected job.
- The code fingerprints both inputs (FNV over the floats). On Enter, `WorldUnchanged` re-reads them. A changed world scans again instead
  of building a stale plan (notice RESCANNED).
- Warnings: the flags of the planner, then these of the tool. Only our own results feed them. No other mod is read.
  - MoneyShort (fee > city money).
  - Renumber (default-named runs exist: the new runs renumber them, SkiRunCatalogSystem ordinals).
  - OtherResort / NoSign (the gate nearest each enabled run's ring center, the tether rule).
  - The NoSign flag means that no enabled piste has a sign in range. NoSignSome means that some pistes have no sign and other pistes have a sign.
    `UnboundPistes` gives the count (the hub field `unbound`, the tooltip "N of M runs"). Cat tracks are not counted. One unbound run alone does not set NoSign.
  - ChecksOff (bit 16) is retired. It read "Anarchy is installed" from the assembly name only.
    The mod cannot read whether the Anarchy toggle is on, so the player could not act on the line. It showed in the hub and in the cursor tooltip.
    Other-mod facts go to labels and log lines only.
- Knobs: Kinds realizes the cached plan again. A change cancels a running job first.
- Plans to pick from (`.Choices.cs`): see ResortPlanner.md. `RunOn` in QuickRunsPlanRules says if a run is on: not left out, and its lift is on or
  the picked plan keeps it.

## Worker
- One job
  (`QuickRunsScanJob`) runs the runs-first planner and the realizer on a worker thread (`Task.Run`). Runs-first cannot be sliced over
  frames, so the tool has no main-thread path. `ResortPlanner.md` (Runs-first in the tool) has the job, the inputs, the knobs and the
  proof lines.
- `QuickRunsToolSystem.Worker.cs` follows the pattern of the tree compose job (Trees.cs: launch with a GC count, stale test, poll + cancel,
  `Task.Run`, collect with `IsFaulted` and the stale drop, the summary fields). The worker touches only its job. It uses no Entities, no
  Unity API, and no log off the main thread.
- States: Idle -> Running (the worker) -> collected on the main thread. Collect:
  - `IsFaulted` -> `Fail(e, "scan worker")` (`!!!` line, tool disabled until the next load, closed when collected in the frame update).
  - Stale (a cancel or a newer request bumped `m_ScanGen`) or `Canceled` -> dropped.
  - Else `m_Published` = the job's result as it is (no later job writes it).
- Cancel (`CancelScanJob`): `DropPreview` during Scanning (right click, region edit, close, load, a knob while scanning). The planner and
  the realizer poll one `AutoPlanCancel`. Only one job runs at a time. A scan requested while a canceled job is still stopping is queued
  (START says "queued"). It launches when that job returns.
- Phase machine: Build needs Preview (Build.cs). While Scanning, the hub refuses build / undo / plant / treesUndo / trees
  (`ScanBlocks`, one HubApply line). A canceled job may still be stopping in Region. Undo / Plant there are race-free (the worker
  reads only its own input, and the tree job reads `m_Published` and its own snapshot copy).
- Plan context (main thread, sorted, spec 4.7):
  - Existing lifts = `LiftCensusSystem.CopyServeLifts` rows (order = `CopyRows`) with a chord sample (10 m) inside the region or within
    150 m of it. The job blocks their stations and a corridor (`ResortPlanner.md`, the inputs).
  - Bottom / Top = the stub tips of the census stations (`StationAt`). NaN when not in the last build.
  - Key = FNV of the EntityRef of the row. TypeIndex = the type of the row.
  - Access = every live road edge in the net search tree within the bounds + 450 m, sampled about every 25 m along its curve.
    It also holds the Welcome Sign nearest the bounds center when within reach. The list is sorted by x then z, with duplicates removed.
  - Tree line = the current estimate of the tree tool unless stale or None, else NaN.
- Logs:
  - START (+ existing lifts, access points with their ms, the inputs, cached plan or a new plan, "queued").
  - DONE (+ worker ms, main ms over frames, worst frame, gc0, then the plan and realize summary).
  - CANCELED (every cancel of a running or queued scan, with the reason, ms so far and progress): always, not only with Diagnostics.
  - `!!!` on a fault.
  - The stale drop (`[probe] scan ... dropped`) and a queued launch: only with Measurement diagnostics.
- Host gates in AutoGenBatch:
  - `WorkerTests.cs`: a job in `Task.Run` equals one on the calling thread. Also a cross-thread cancel, progress and the snapshot contract.
  - `WorkerTests.cs`: the Kinds re-realize, the planner inputs and the dump round trip.
  - `RunsFirstPlannerTests.cs`: the planner object.
- The snapshot buffers swap at launch, not at publish. The planner holds its buffer from launch on, so the swap must happen then.
- The access collection is not sliced over frames (its ms is in the START line: slice it if the field shows it over 2 ms).
- Only the nearest Welcome Sign is an access point (the sign set is private to SkiRunOwnershipSystem).

## Build
- Build refuses when the city cannot pay the preview total (`QuickRunsRules.CanPay`, unlimited money reads 2e9, PlayerMoney.kMaxMoney).
  With a Resort plan, the total is the fee of the runs plus the estimate of the proposed lifts that are on (`LiftCostOn`, plan 3.3).
  The MoneyShort warning uses the same sum.
- After the build (`FinishBuild`), the lifts do NOT follow on their own (the code comment in FinishBuild): the hub's Build lifts starts the queue (`ResortLiftBuildSystem.BuildAll`, plan
  3.2: runs first, then lifts). A stopped build does not start it. The plan sheet stays (StationPlaceToolSystem.md).
- Trees and run definitions never share a frame: a build with the tree filler on clears the tree preview and builds on the next frame.
- The build is staged (`BuildTrails`, QuickRunsToolSystem.Trails.cs). Smoothness wins over speed.
  - The enabled runs that make a trail queue up, cat tracks first. Each frame queues `TrailChunkRuns` (6) `TrailSystem.RequestPlanned`
    calls. TrailSystem applies them at PostTool (the trail rules, the fee into `m_Paid`, the sign link, a name). The frame after, the
    tool takes the answers (`TakePlanned`, matched by tag) and fells the wild trees inside each built trail (`TrailSystem.FellTreesIn`).
  - Hub and tooltip show "Building runs N / M".
  - Right click or the hub Stop (`RequestStopBuild`) ends the build at the next chunk boundary.
  - Closing the tool keeps what is built; the chunk in flight is built by TrailSystem that frame and stays too.
  - Every chunk joins one batch, so Undo removes all of it.
  - Notices: BUILT, STOPPED, PARTIAL_TRAILS (a trail refused by the trail rules, a major road, the city limits or the money).
  - While building, every hub knob and Enter wait.
- 150 frames after the build, the tool logs one bind line: trails bound, signs, paid (`m_Paid`), charged against the preview total.

## The obstacles have an order of their own
The first Build click after a scan only scanned again, with the game paused and nothing built. The log showed the same counts, the same plan
and another input print. The cause: the print hashed the obstacles in the order of the entity queries. That order is the order of
the game's chunks. An entity moves to another chunk when the game adds a component to it or removes one, also while the game is paused.

`QuickRunsRules.SortObstacles` now sorts the list by kind and by the print of each ring, and prints the sorted list. The planner reads the
list in this order too. The print has three parts: areas, runs, rail. Thus the log of a rescan names the part that changed and the
two counts. `tests/AutoGenBatch/QuickRunsTests.cs` (ObstacleOrder) checks it.

## Short pieces
The realizer cuts a run where another run crosses it, and it plans short runs around learning areas. Pieces of 30 to 60 m became trails
with a name, a number and a row. `QuickRunsRules.TidyShort` runs on the worker after the realizer and before the plans to pick from. It
reads each piece under 100 m:

- The next piece of the same planned run (gap at most 40 m), or another run that goes straight on at the same spot (at most 15 m): the two become
  one trail. The longer one takes the line, the length and the area. The other one keeps its place in `Runs` with `PartOf` set. It
  makes no trail (`TrailOf` is null), it counts nowhere, and it is drawn and switched with its trail.
- A short run never makes an easier trail harder. No join crosses a surface, an unowned tile, a rail track or water.
- A short piste that is left joins two others from the side. It becomes a cat track, 12 m wide. The way stays, and it is no trail in any
  count. A cat track has no number.

The indices of `Runs` do not change, so the graph, the groups and the toggles stay valid. Trails that a city already has do not change. The hash of
the realizer in the test host is the one before this step.

## Undo and refund
Undo works from the hub's Undo button only. Right click never undoes a built batch. Each trail of the batch goes through
`TrailSystem.RequestDeleteNoUndo`, which refunds its `m_Paid` when the queued delete applies. A trail deleted meanwhile is skipped.

The code clears the batch list on load and when the tool closes. The bind check line survives a close.

Scan after Undo: the build drops the plan (`FinishBuild`, phase Region), so Undo starts `ScanAfterUndo` 2 frames later (`ScanAfterUndoFrames`). This occurs when the region is closed, the tree filler
is off, and no build or tree cycle runs (`ScanAfterUndoPossible`, checked again at the scan). A scan in flight starts again. The notice is UNDONE_RESCAN, or
UNDONE when there is no scan. The obstacles are again those of the scan before the build (`m_AreaQuery` skips the Deleted runs). Thus the
plan cache usually gives that plan back. The scan replaces the lift sheet (`PublishSheet`), as a scan by hand does. While Undo is possible, the
lift queue has not run, because the queue closes the tool, and the close ends the Undo. Thus no sheet row of this build is Built.
The picked plan and the player's changes come back with the scan (ResortPlanner.md, Plans to pick from).
The trees that the build felled stand up again (`BatchRun.Felled`, `TrailSystem.RequestStandTrees`). The request is in the same queue after the
deletes, thus the undone trails do not hold their ground. A tree stays away when a trail, a road, a building or another object took its place.
The trees of a trail that the player deleted before the Undo stay felled.

## Tree filler
- The filler uses the compose path of the glade tool with a fill mask. It calls `SkiGladeCompose.Compose` with
  `ComposeInput.Fill = GladeMask` (holes = our runs and the enabled candidates plus 3 m, ground = the snapshot, ceiling = the tree line).
  The layer is `LayerFiller`. The glade levels give the density. The caps are 4000 plant / 4000 remove (SkiGladeToolSystem.Tuning).
- Census: filler members are Own, every other tree Existing. Owner-placed and burning trees stay fixed. The
  glade census treats LayerFiller as wild (thinnable).
- Tree line: `SkiGladeTreeLine.Estimate` over the wild trees within 500 m (95 %). The code clamps the value to
  [ground min, ground max + 10 m] (one step above the top = no tree line inside the region). The hub steps it by 10 / 50 m. The overlay
  draws the contour (`SnowLineRules.MarchingSquares`, 65 x 65 grid). The grid is the region's bounding square, so the contour is
  clipped to the region (`QuickRunsRules.ClipToRegion`) before it draws.
- Species: every TreeData prefab with wood > 0 that is not a placeholder, sorted, grouped by `SkiGladeSpecies`. The chips are Conifer
  (default), Deciduous, Palm, All trees, or one species.
- Tagging: this tool is the second `IGladeTagSource` of `SkiGladeTagSystem` (run Null, LayerFiller, variant 0). `OnTagged` records the
  planted batch and learns the skip slots (positions the game refused) per plan key.
- Plant is staged too. It works in slices of `FillerSliceTrees` (2000, under the glade caps) per apply. Each re-compose after an apply
  plants the next slice by itself until the compose reports complete. In "Planting trees N / M", N = planted by this Plant and
  M = `TreeToPlant` at the start, the shortfall of the whole slope, not of one slice. Right click or the hub Stop (shown in place of
  Plant) ends it after the slice in flight. A blocked apply or a refused re-compose ends it with that notice. Every slice joins the tree
  batch, so Undo trees removes all of it.
- Undo emits the thin definition for the batch (vanilla refunds Recent trees). Undo trees takes one apply frame.

## Overlay
The overlay draws candidates in the palette of the piste map (`SkiPisteMapSystem.PisteFill / PisteOutline / PisteOutlineWidth`,
`PisteMapRules.SolidRing / DashRing`). Natural runs are dashed, left-out runs are thin gray, and refused runs are red. A ring marks each
top cluster (hover: "beginner lift", "mid-station", "one lift here serves N runs": pods are kept and labeled). The region
is white, amber near the 9 km2 cap, and red over it. The tree-line contour is green. The code caches the pieces when the preview changes.
Widths follow the camera zoom like the map. The piste map hides itself while this tool is open (`SkiPisteMapSystem.ToolHidesMap`).
The plan lines take the line scale of the map at the camera zoom (`VanillaOutline`, SkiPisteMapSystem.md "Line width").
These are the run and cat track pieces, the lift chords and the edges of the marks. The region, its corners, the tree line, the disc sizes
and the dash lengths keep the marker scale (`PisteMapRules.WidthScale`).

Runs-first plans have up to about 170 areas, and 60 to 100 of them are cat tracks:
- A cat track draws as its center line in yellow (`CatTrackColor`, 2.4 m wide). A ring of 10 m is two lines next to the pistes, and the two would not read apart.
- A graded piste draws as a piste. Round 2 paints it, and the overlay says nothing about grading.
- `Thin` cuts each ring to 1.5 m (a track line to 3 m) with Douglas-Peucker before it becomes pieces. A realized ring has a vertex each meter.
- The piece budget `MaxPieces` went from 4096 to 12288. An area that does not fit is skipped whole and counted. One WARN line per published
  plan names the count (`QuickRuns [overlay]`). The plan marks have their own cap (half the budget) and one WARN line too.

## Tooltip
`QuickRunsTooltipSystem` (the pattern of the cat track tooltip, UpdateAfter TempCostTooltipSystem) shows these lines:

- The step prompt, always.
- Region size as a ProgressTooltip against the cap plus vertical.
- Scan progress.
- The refusal status.
- Totals: the pistes, the cat tracks (a line of their own), the mix counts, fee, skiers a day. The mix line drops "of {target}" when the planner gives no target.
- Tree counts and the tree line.
- The progress line of the build or the planting (QUICK_BUILDING_PROGRESS / QUICK_PLANTING_PROGRESS, the same templates the hub uses).
- Up to 8 warnings.
- The line of the hovered cluster, or of the hovered lift group ("Runs from P2: ...", "Other runs: ..."). A hovered lift also shows how its line builds.

The site verdict is one line (`QUICK_SITE[Gentle|Steep|VerySteep|Beyond]`, "average N %") in the Region step and the preview.
The mean grade comes from two sources:

- `QuickRunsRules.EstimateMeanGrade` in the corner phase: about 300 samples inside the ring, central differences over a 20 m window,
  capped at 200 % per sample, recomputed on every corner edit.
- `AutoPlanResult.MeanGrade` after a scan: the mean of the 20 m cell grade of the planner over the open cells, with the same cap. The
  code sets it before the refusal ladder. It is logged as `mean grade` in `[scan] DONE`.

Tiers by whole percent: under 25 Gentle, 25-44 Steep, 45-57 Very steep, 58+ Beyond (QuickRunsRules.SiteTierOf).
Keys: `SkiResort.Tooltip.QUICK_*` (LocaleEN.cs).

## Hub
The code pushes `quickRuns` (QuickRunsState) while the panel observes it, when `HubRevision` (bumped on every visible change),
availability or activity moved. Every hub action is `quickRunsSet(key, value)` -> `HubSet` (plan, kind, scan, build,
undo, trees, plant, treesUndo, treeLine, group, species, level, stop). C# clamps every value and logs each call. While a build or a
planting is in flight, it refuses every key but stop ("busy"). Progress fields: buildDone / buildTotal, planting, treesDone / treesTotal.

The Snowmaking chip follows the pump house of the region's ski area until the player sets it (`DefaultSnowmaking`, `m_SnowmakingPicked`). The area
is the nearest Welcome Sign of the region's middle. One region has one answer, also when its trails bind to two areas. It is worked out when the
tool opens, when the corners change and at a scan. A plan on screen never changes by itself.

## Resort Planner hub side (task A7, `QuickRunsToolSystem.Plan.cs`, `QuickRunsPlanRules.cs`)
- **Toggles**: `m_OffPods` / `m_OffLifts` hold plan keys (`PlanPod.Key`, `PlanLift.Key`), so they survive a new realize of the same plan. A new region and
  `ResetAll` clear them. `RefreshEnabled` (Scan.cs, one added test: `&& !PlanLeftOut(r, i)`) leaves a run out in these cases:
  - Its pod is off.
  - The lift of its pod is off.
  - The lift whose corridor seeded it is off (`ResortPlan.RunPod / RunLift`).

  Nothing is re-planned. The totals, the fee, the overlay and Build follow `m_EnabledByIndex` as for a single left-out run. Both keys are
  no-ops without a Resort preview.
- **Picks** (UpdateInput, Preview), in this order:
  1. A click within 15 m of a lift chord (Bottom -> Top) toggles the lift.
  2. Else a click on a run is the v1 toggle.
  3. Else a click within 40 m of the TopCenter of a pod (the cluster ring) toggles the pod.

  Hover (tooltip) uses the same picks without the click.
- **Plan around this lift**: this works in the Region phase, with no corners, on a press within 30 m of a census station
  (`LiftCensusSystem.StationAt`) whose lift has chords. The region becomes the corridor polygon of `QuickRunsPlanRules.AroundRegion`.
  The polygon extends 150 m each side of the Douglas-Peucker simplified chord line. It extends 400 m past the bottom station along the
  fall line of the terrain at the bottom. On flat ground it extends along the lift's own axis. The half width shrinks by 15 % steps until the
  area fits 9 km2. Right click clears those corners at once. The click does NOT scan: the player presses Scan or Enter. The lift becomes
  pinned the usual way (`CollectPinned` takes every census lift with a chord within 150 m of the region). A station without a line yet
  logs `[around]`, and the click places a corner as before.
- **Tooltip** (`QuickRunsTooltipSystem`): with a plan, it shows the plan line (QUICK_PLAN_LINE), the honest mix and the site detail line
  (there is no proposal note). The pod or lift under the cursor gets one line (QUICK_POD_LINE / QUICK_OTHER_LINE / QUICK_LIFT_LINE), and the lift also gets its verdict.
  The empty Region step shows QUICK_AROUND_LIFT when the census has a station. Texts: the QUICK_* keys (`QUICK_SITE_DETAIL`, `QUICK_LIFT_ID_PINNED` = "Existing lift", `QUICK_OTHER_LINE`). The hub mirrors them in
  hubText.ts.
- **Plan sheet**: `FinishScan` gives the proposed lifts of the published plan to `ResortLiftBuildSystem.LoadFromPlan`
  (`PublishSheet`). `TogglePlanKey` keeps the `On` flag of the rows in step (`SyncSheetToggles`). StationPlaceToolSystem.md has the
  sheet, the queue and the marks outside the planner.
- **Logs**:
  - `QuickRuns [toggle]: pod B OFF / lift P1 ON - N of M run(s) enabled, fee F`
  - `QuickRuns [around]: ...`
  - `QuickRuns [hub]: lifts=3 - lifts` / `pod=... - pod B off` through DrainHub.

## Probes (Measurement diagnostics on)
The `[probe]` lines are:

- Snapshot parity (64 points, snapshot vs the height read of the game).
- Per-stage scan cost (Mono).
- The trail requests per chunk.
- The build chunk times: `[probe] build chunk K` (trails made, built so far, trees felled, ms wall and frames).
- The planting slice times: `[probe] planting slice K` (planted so far, ms wall and frames since the last slice).

The end line of the build and the end line of the planting always give the total wall time (diagnostics off too). So the field test
reports the real number. UNVERIFIED: the chunk and slice sizes (6 trails, 2000 trees) are first guesses. Tune them from these lines.

## Lift build and the planner
- The lift build closes the planner: Build lifts (or a row's Build) makes the station placer the active tool. That closes this tool
  (`OnStopRunning`: region, toggles and Undo end). A queue run started while this tool is open (`ResortLiftBuildSystem.StartQueue` calls
  `KeepRegionForLiftBuild`) keeps the region's corners over that close (`m_KeptCorners`, only while `QueueRunning`). The next open restores
  them (`RestoreKeptRegion`, the `[tool] running` line says "the region ... is back"). `ResortLiftBuildSystem.TickReturnToPlanner` opens this
  tool again once the queue has ended and the default tool is active. A line that waits for a hand fit keeps the lift tool open. The planner
  comes back after the player's build or Escape. Another tool taken by the player drops the kept corners (`DropKeptRegion`). The Undo of the
  run build still ends with the close. A load clears the kept corners.
- Undo trees over the lift build: the close that keeps the region keeps the tree batch too (`QuickRunsRules.KeepTreeBatchOnClose`,
  `KeepTreeBatchOverClose`). Otherwise every close would run `ClearTreeBatch` and Undo trees would be gray after Build lifts. An undo in flight ends at
  that close: its applied slices leave the batch (`QuickRunsRules.CompactBatch`). The reopen (`RestoreKeptRegion`) drops the trees that no
  longer exist (`PruneKeptTreeBatch`). The lift corridor fells trees (LiftLineToolSystem.Trees.cs). So the hub count and the undo hold
  live trees only. `EmitThinDefinition` skips a dead or Deleted entity anyway. `DropKeptRegion` (another tool) drops the batch with the corners.
  Log: `[region] ... corner(s) and N undoable tree(s) kept`, and the `[tool] running` line ends with "N tree(s) still undoable (M gone since
  the close)". AutoGenBatch proves the pure rules (quick).
- The order: Region, Scan, Build runs, Trees, Lifts (`hubRules.PLANNER_STEPS`). Trees come before the lifts because a lift line fells
  the trees in its corridor when it builds (LiftLineToolSystem.Trees.cs). The filler's holes are the runs only. Trees planted after a lift
  grow back into its line. The hub draws the step strip (QuickRunsControls.tsx.md).
- The piste map hides only while this tool is open, and draws cat tracks thin in this tool's cat-track color (SkiPisteMapSystem.md).
- The one green overlay this tool draws is the tree-line contour
  (0.35/0.85/0.45, 1.5 m x zoom). It is marched over the region's bounding square (the longer bbox side), so it is clipped to the
  region before it draws. No other overlay draws
  green while this tool is active. The piste map hides, and the merge overlay is hub-armed. The lift-tool, station and outline
  overlays need their own tool. Lift chords take the Home color (green for a green home) but stay between plan stations inside the region.

## Rail is an obstacle

- The planner does not lay trails and lifts across a rail line. Roads stay passable on purpose. Rail is its own
  class, `AutoObstacleKind.Rail`, appended. It is memory only (the scan dump writes the byte).
- `CollectRail` reads every Edge + Curve + Composition with TrainTrack, TramTrack or SubwayTrack and no Road (a tram in a road stays with
  the road). It is the same query shape as SkiHazardSystem.Tracks. Kept only at grade (`PlanGeometry.RailAtGrade`): not a tunnel
  (vanilla's test, as SkiHazardSystem.TunnelEdge reads it), not raised at both ends (Elevation of RailRaisedM or more, a bridge).
- Each edge becomes quads of its composition's width (`NetCompositionData.m_Width`, fallback 4 m half width), one per RailStepM
  (`PlanGeometry.RailRings`). The quads enter the obstacle print, so Enter sees a new or removed line.
- Three layers keep it. The planner's cells (`InputsFrom`, clearance RailClearanceM). The realizer's lattice (FBlockHard, so pistes and
  cat tracks, `CheckTrack` through `PlanGeometry.BlocksTracks`). The final `ObstaclesClear`. The bite proof had to switch off all
  three: with any one of them on, nothing crossed.
- A lift line may still span the line. The planner blocks cells, not chords, as for water. A station's center
  keeps only the cell-level gap (7 m in the AutoGenBatch fixture), so its lot can reach the track. Whether the game then refuses that
  station at build time is unverified.
- Gate: AutoGenBatch RailTests (rules + the ft5-r1 fixture with a line across the region).

## Station lots clear of rail, the region's vertical, plan labels

- Station lots and rail. Lift lines still span rail (real lifts cross it). A planned station's whole lot
  now keeps RailClearanceM from the track: `PlanGeometry.LotClearOfRail(center, StationHalfDiagonalOf(type), rails)`. The scan job
  hands the rail rings to the planner (`RunsFirstInputs.Rail`, `Grid.Rail`). `PadFree` reads them. So every pad pick (`FlatCell`,
  `LineFits`, the spread moves) refuses such a spot. `LotClashes` counts a lot on rail, and `ClearLots` moves it as the last word.
  The fixture's nearest station is 44 m off the line.
  Gate: AutoGenBatch RailTests (LotClearOfRail rules, the fixture check over every lot). Bite: `g.Rail = null` fails the fixture.
- Region vertical. The ground range is not taken under the corners only (that would miss a crest inside the outline).
  `QuickRunsRules.GroundRange` samples the corners, each edge and a grid
  of at most 4000 points inside (10 m apart at least). The tooltip reads "Vertical in the region". The hub row shows it as a height
  (`meterArg(..., Unit.Height)`), not as a length (it showed yards in imperial). Grid sampling can miss a sharp summit by a few meters.
- Plan labels: `PLAN_LIFT` / `PLAN_LIFT_ONE` by `QuickRunsPlanRules.CountKey` ("reaches 1 trail", "reaches 3 trails"). The pod
  tooltip's counts use `QUICK_TRAIL_COUNT(_ONE)` and `QUICK_TRACK_COUNT(_ONE)`. The labels' material takes the render queue after the
  overlay curve material's (`RunLabelRules.QueueAbove`). So they draw over the plan lines. The HDRP bands come from the game's HDRP DLL.
  UNVERIFIED in game: that the curve and text materials share an HDRP band. The INFO line "PlanLabels: text queue N, plan line queue M,
  labels drawn at K" says which case applies.
