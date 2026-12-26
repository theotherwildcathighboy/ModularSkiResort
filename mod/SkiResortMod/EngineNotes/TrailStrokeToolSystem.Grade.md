# TrailStrokeToolSystem.Grade: the trail tool's Cat track mode

r247 (DESIGN option A) folded the cat track tool into the trail tool. The player sees it as the shapes Graded road
and Dig only (the hub's Shape row, `setDrawRun("ground")`). The pure solve is `CatTrackGrade.cs` and `CatTrackGradeSolve.cs`
(EngineNotes/CatTrackGrade.md). The mode rules are in `CatTrackModeRules.cs` (TrailBatch TB-CT). The engine half is
`TrailSystem.TrackEarth.cs` and `TrackBed.cs` (EngineNotes/TrailSystem.TrackEarth.md, EngineNotes/TrackBed.md).

## The mode

- The player draws strokes as in Trail mode. Each stroke becomes a pending piece. Several pieces can wait for Create.
- One width for every piece. The width starts at the `CatTrackWidthM` setting after a load or a change of that setting. A Ctrl +
  wheel width stays across mode switches (`m_WheelOption`, TB-CT11). Ctrl + wheel
  changes it (8-32 m, `CatTrackModeRules.ClampWidth`). The brush ring follows each wheel tick. The pieces take the width when the
  wheel has rested for `WheelWidth.RestFrames` (8) updates, so a wheel spin re-solves the pieces once (TrailBatch TB-CT11).
  `TrailPending.OneWidth` sets every piece to that width, with no history step. Dig only has its own
  wheel (`m_DigWheel`, 8-12 m, 10 at the start and after a load). So the check changes neither width.
- Hard corners stay. `CatTrackModeRules.SmoothCornered` cuts the stroke at each turn of 60 degrees or more and smooths each
  part alone. The corner point gets `PointControl | PointCorner`.
- No edge handles in this mode. The control nodes move as in Trail mode.
- The build kind is `TrailCatTrack` with `FlagTwoWay` (`BuildKind`, `BuildFlags`). The dock's Groomed does not apply, its lights and signs do. The guns have a check of their own (`CatGuns`).
- Dig only (code name Ski way) is `setDrawRun("ground", 2)`. The next load starts without it.

## Switch between Trail and Cat track

The pending pieces and their undo steps survive the switch (`SetCatTrackMode`, `Closed(true)`, TrailBatch TB-CT13).

- Trail -> Cat track: `TrailPending.Retype` runs `CatTrackModeRules.ToCatTrack` over every piece and every undo step. Each piece
  takes the one width (the wheel width, or `CatTrackWidthM` when it is new). The spine point nearest each hard corner becomes a control node with
  `PointCorner`. No point moves. Then the pieces start their solves.
- Cat track -> Trail: the solves are canceled (`GradeBookClear`). The pieces keep their shape, width and corner nodes, and become
  ordinary trail pieces.
- The undo steps stay valid. A step is an array of pieces, and the switch converts each one the same way. An undo after the switch
  brings back a piece of the new mode.
- A create in flight keeps its report. Its sent pieces are not converted before the report, because the report matches them by object.
- Bowl and Park still drop the pending trail (`SetAreaMode` and `ActivatePark` run `Closed()`).

## Solve split: quick on every revision, full debounced on a worker

`TrackSolveBook` keeps one entry per pending piece. An entry belongs to one piece object, one set of params and one world stamp
(`CatTrackModeRules.WorldStamp`: `TrailSystem.Version` and `TrailSystem.TerrainKey`). A trail built or changed, or a terrain epoch,
re-solves every piece (TB-CT10).

1. `UpdateGrade` runs each update in the mode. When the pending revision or the params change, `Sync` makes new entries.
2. `SolveQuick` runs on each new entry on the main thread. It finds the grade path from the spine points, the ground, the rect,
   the obstacles and the quick profile. Then it draws the overlay lines. It never builds a raster (GradeBatch GR-31 gate).
3. After `GradeDebounceMs` (150 ms, or at once with "Build on release"), with no drag in progress, `LaunchFull` starts `GradeSolver.Run` on a worker. The input is a
   `HeightSnapshot` of the rect and the wet layer (`TrackBed.TryInput`). One job runs at a time.
4. `PollGrade` takes a finished job. A result for an entry that left the book is dropped (`Take`).

A new revision drops the entries of the changed pieces. Cancel, a close, Bowl, Park and a load call `DropPending`. A switch
between Trail and Cat track calls `GradeBookClear`. `DropPending` calls `GradeClosed`, and
`TrackSolveBook.Clear` cancels the job in flight (`GradeCancel`). A read outside the snapshot, or a rect over
`TrackBed.MaxSnapshotTexels`, solves again inline on the engine sampler (log mode "engine").

## Create

`CreatePending` calls `CreateCatTracks` in this mode.

1. Each piece finishes its solve now (`FinishGradeNow`).
2. A piece that is not feasible, or that trips a guard, refuses Create. The tool focuses that piece and shows the reason
   (`TrailSystem.SayGrade`). Nothing is queued.
3. Else the tool queues ONE `Op.CatTracks` request with the pieces in join order (`CatTrackModeRules.JoinOrder`: a branch after the
   piece it meets). Each piece carries the joins it previewed. The trail it builds is `TrailEditRules.FromLine` of the graded center
   line (DESIGN 3.A.3), so the bench and the trail agree at a hard corner.
4. The pending pieces stay. TrailSystem applies the request in PostTool (EngineNotes/TrailSystem.TrackEarth.md) and reports
   `LastCatTracks` (the pieces built in join order, the refused or failed piece).
5. The tool's next update reads the report (`CatCreateReported`, `CatTrackModeRules.AfterCreate`). Every piece built: the pending
   trail goes. Else the pieces not built stay, and the refused or failed piece gets the focus. A refusal before the first write keeps
   every piece and its undo steps. After a partial write the undo steps go, because an older step still holds a built piece (TB-CT9).
   A second Create waits for the report. Until the report, the tool takes no input and no width change (`CatCreateInFlight`).
   The report finds the built pieces by object. A piece that changes before the report is a new object, so it stays pending though
   built. A second Create then builds it twice. The gap is one update: a hub Create runs after PostTool, and the input runs before
   the report.

The dock, the readout and Create price the same shape: `CatTrackModeRules.BuiltShape`, `FromLine` of the graded center line, kept on
the piece's solve entry. A piece without its quick solve yet is priced as drawn. `CreatePending` syncs the book before it prices, so
the money check at the dock is the check of the apply (TrailBatch TB-CT14).

## Overlay and tooltip

- The grade lines (the flat top's edges in the band color, cut and fill ticks, the guard ring) go through the r246 job queue
  (`TrailOverlayQueue`). The tool never draws on the overlay buffer from the main thread (TrailBatch TB-OV7, TB-CT8).
- `TrailTooltipSystem.Grade.cs` adds two lines at most, right after the rating. The first is the plan line of the focus piece. While
  it shows, the rating line stays off: the plan names the graded steepest part, the rating that of today's ground (one steepest
  value). A drag or a stroke being drawn shows no plan, so the rating shows then. A cat track has no skiers line (`TrailRules.ReadoutSkiers`). The
  second is the first of these that applies: the guard, the last refusal of Create, the climb on foot. After them come "Checking the
  ground...", the steep-bank note and Dig only. The Cat track readout is five
  lines at most (`TooltipFlipRules.Cap` after `WarningsFirst`, TB-CT12). The keys are `SkiResort.CatTrack.*` (GradeBatch GR-23).
- A climb on foot (EngineNotes/TrackClimbRules.md) is a warning. The stroke in the hand uses today's ground. A pending piece uses
  its solved profile. The stretch is marked in amber on the ground. "Build on release" builds at once, so `TrailSystem.SayGrade` says
  it again after the build.

## Rate on release (all modes)

A held stroke up to `TrailRules.RateLiveMaxM` (1,000 m) gets the ring rating once it holds still (`TrailRules.RingDue`).
A longer stroke shows the estimate and "Rated on release" while the button is held. The release makes the pending readout, and that
readout runs the ring rater once (TrailBatch TB-CT7).

## Logs

- `Trail tool [mode]`: each mode change, with the width and the grade params.
- `Trail tool [grade]`: each quick solve, each full solve with its cost (main thread ms, worker ms, mode, snapshot size), each refusal.
- `Trail tool [track]`: the apply (TrailSystem.TrackEarth.cs).
