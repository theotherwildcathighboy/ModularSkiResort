# SkiResortHubUISystem.DrawRun: the Trail tile and its option row

`SkiResortHubUISystem.DrawRun.cs` is the partial of the hub's C# side that serves the Trail tile and its option row in the hub's build
dock. SkiResortHubUISystem.md describes the hub as a whole.

## The Trail tile

The strip's run tile has the id `runGroomed`. The id stays for gate R16 and for the saved tile order. The tile opens the trail tool
(`TrailStrokeToolSystem`). In that tool a stroke draws a trail, and the bowl brush paints a bowl. The tool's own handles edit, step
back (right click), undo (Ctrl+Z), and split, join or cut. Delete is in the dock's bar and in the trail's hub row.

No hub path opens the vanilla area tool with a run prefab, so no hub path paints a 1.0-style run area. Old runs meet the conversion card.
Cat track is a mode of the trail tool (r247, `setDrawRun("catTrack")`, `DrawRun.catTrack`). The retired tiles (`runNatural`,
`runSnowmaking`, `runNight`, `runCatTrack`) stay in the catalog table for gate R16 but are not sent.

## The option row

The option row is the binding `drawRun` (bindings.ts `DrawRun`). It offers these options:

- Trail or Bowl, the tool's mode.
- Groomed, the trail kind.
- The Snow guns and Lights features, each on or off. Snow guns follow the ski area's pump house until the player sets the check
  (EngineNotes/TrailStrokeToolSystem.md, New trails and snow guns). A trail's props follow the density option (`TrailPropRules`).
- Signs, which sets a new trail's `FlagSignsOff`. Signs are on by default.
- Build on release (`direct`), in Trail and Cat track mode. On at start, kept for the session.
- Snapping (`snap`), in Trail and Cat track mode. On by default (`TrailStrokeToolSystem.Snapping`).
- Even slope in Cat track mode (`evenSlope`). It writes the option `CatTrackGradeConstant` and saves it, so it stays for the next game. The
  pending pieces re-solve at the next update (`UpdateGrade` compares the params).
- Snowmaking in Cat track mode (`trackGuns`). On at each load, for new tracks only. Existing tracks keep their flags. The build fee is the same.

These options set the kind and flags that the tool builds with (`TrailStrokeToolSystem.Kind` / `Flags`). A natural trail and a bowl
carry no features (`TrailRules.FeaturesOf`).

## The picked trail

`picked`, `pickedName` and `pickedBowl` are the trail the player clicked in the tool. The dock then shows its bar in place of the Mode chips. `op` is the
act that waits for a press on it (`TrailOp`). `setDrawRun "op"` with the act's number arms it, and the same number again takes it off.
`setDrawRun "deletePicked"` deletes the trail (refunded, undoable).

## Park pick

The Park mode picks a trail on the map. `setDrawRun "park"` with 1 opens the tool waiting for a groomed trail
(`TrailStrokeToolSystem.ParkPick.cs`). The value 0 returns to the stroke. The struct carries the pick state and the picked trail (entity
and name) for the dock.

## Pending trail, Create and Cancel

With "Build on release" off, a released stroke stays pending until Create (`TrailStrokeToolSystem.Pending.cs`). The struct carries `pending` (a trail waits) and
`pendingBlock`. The value of `pendingBlock` says why Create is off: a `TrailRules` refusal key or "REFUSE_MONEY". It is "" when Create may
go. `setDrawRun "create"` and `setDrawRun "cancel"` (the value is ignored) are the dock's Create and Cancel cells.
