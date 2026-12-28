# SkiResortHubUISystem.DrawRun: the Trail tile and its option row

`SkiResortHubUISystem.DrawRun.cs` is the partial of the hub's C# side that serves the Trail tile and its option row in the hub's build
dock. SkiResortHubUISystem.md describes the hub as a whole.

## The Trail tile

The strip's run tile has the id `runGroomed`. The id stays for gate R16 and for the saved tile order. The tile opens the trail tool
(`TrailStrokeToolSystem`). In that tool a stroke draws a trail, and the bowl brush paints a bowl. The tool's own handles edit, step
back (right click), undo (Ctrl+Z), and split, join or cut. Delete is in the dock's bar and in the trail's hub row.

No hub path opens the vanilla area tool with a run prefab, so no hub path paints a 1.0-style run area. Old runs meet the conversion card.
A cat track is a trail whose ground is a graded road (`setDrawRun("ground")`, `DrawRun.catTrack`). The retired tiles (`runNatural`,
`runSnowmaking`, `runNight`, `runCatTrack`) stay in the catalog table for gate R16 but are not sent.

## The option row

The option row is the binding `drawRun` (bindings.ts `DrawRun`). It offers these options:

- The Shape: Trail, Graded road, Dig only or Bowl. The first three are `setDrawRun("ground")` with a `TrailGround`. The struct keeps
  `catTrack` (a graded road) and `skiWay` (it only digs). A graded road is the kind `TrailCatTrack`: no saved type is new.
- Groomed, the trail kind. A graded road does not have it: it is groomed without a shed.
- The Snow guns and Lights features, each on or off. Snow guns follow the ski area's pump house until the player sets the check
  (EngineNotes/TrailStrokeToolSystem.md, New trails and snow guns). A trail's props follow the density option (`TrailPropRules`).
- Signs, which sets a new trail's `FlagSignsOff`. Signs are on by default.
- Build on release (`direct`), for a trail and a graded road. On at start, kept for the session.
- Keep to (`target`), for a trail: Any, or the rating a new trail stays in, in the player's run grading. It blocks nothing. It is
  `TrailStrokeToolSystem.TargetBand`, kept for the session, and it has no part in the save.
- Snapping (`snap`), for a trail and a graded road. On by default (`TrailStrokeToolSystem.Snapping`).
- Even slope of a graded road (`evenSlope`). It writes the option `CatTrackGradeConstant` and saves it, so it stays for the next game. The
  pending pieces re-solve at the next update (`UpdateGrade` compares the params).
- Smooth rolls of a graded road (`smoothRolls`). The same with the option `CatTrackSmoothRolls`. Each of the two turns the other off.
  They are two chips in one cell, because the dock's two pages hold eight single cells and a graded road uses them all.
  A file that has both on (edited by hand) means Even slope.
- Snowmaking on a graded road (`trackGuns`). On at each load, for new tracks only. Existing tracks keep their flags. The build fee is the same.

These options set the kind and flags that the tool builds with (`TrailStrokeToolSystem.Kind` / `Flags`). A natural trail and a bowl
carry no features (`TrailRules.FeaturesOf`).

## The picked trail

Its regrade (`regradeTo` to `regradeWhy`, key `regrade`) is in EngineNotes/TrailRegrade.md. The tool takes the click in its next update.

`picked`, `pickedName` and `pickedKind` are the trail the player clicked in the tool. The dock then shows that trail and its acts only. `op` is the
act that waits for a press on it (`TrailOp`). `setDrawRun "op"` with the act's number arms it, and the same number again takes it off.
`setDrawRun "deletePicked"` deletes the trail (refunded, undoable).

## Park features

`setDrawRun "park"` with 1 opens the park features of the picked trail (`ActivatePark`). It is refused when no groomed trail is picked. The value 0
(the dock's Done) returns to the stroke with that trail picked. The struct carries the trail (`parkTrail` and its name) for the dock.

## Pending trail, Create and Cancel

With "Build on release" off, a released stroke stays pending until Create (`TrailStrokeToolSystem.Pending.cs`). The struct carries `pending` (a trail waits) and
`pendingBlock`. The value of `pendingBlock` says why Create is off: a `TrailRules` refusal key or "REFUSE_MONEY". It is "" when Create may
go. `setDrawRun "create"` and `setDrawRun "cancel"` (the value is ignored) are the dock's Create and Cancel cells.
