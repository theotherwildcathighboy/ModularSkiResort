# SkiResortHubUISystem.DrawRun: the Trail tile and its option row

`SkiResortHubUISystem.DrawRun.cs` is the partial of the hub's C# side that serves the Trail tile and its option row in the hub's build
dock. See SkiResortHubUISystem.md for the hub as a whole.

## The Trail tile

The strip's run tile has the id `runGroomed`, kept for gate R16 and for the saved tile order. It opens the trail tool
(`TrailStrokeToolSystem`). In that tool a stroke draws a trail, the bowl brush paints a bowl, and the tool's own handles edit, delete
(right click), undo (Ctrl+Z), and split, join or cut (Shift).

No hub path opens the vanilla area tool with a run prefab, so no hub path paints a 1.0-style run area. Old runs meet the conversion card.
The Cat track tile stays: `CatTrackGradeToolSystem` builds trail cat tracks. The retired tiles (`runNatural`, `runSnowmaking`,
`runNight`) stay in the catalog table for gate R16 but are not sent.

## The option row

The option row is the binding `drawRun` (bindings.ts `DrawRun`). It offers:

- Trail or Bowl, the tool's mode;
- Groomed, the trail kind;
- the Snow guns and Lights features, each on or off (a trail's props follow the density option, `TrailPropRules`);
- Signs, which sets a new trail's `FlagSignsOff`; signs are on by default.

These set the kind and flags the tool builds with (`TrailStrokeToolSystem.Kind` / `Flags`). A natural trail and a bowl carry no features
(`TrailRules.FeaturesOf`).

## Park pick

The Park mode picks a trail on the map. `setDrawRun "park"` with 1 opens the tool waiting for a groomed trail
(`TrailStrokeToolSystem.ParkPick.cs`); 0 returns to the stroke. The struct carries the pick state and the picked trail (entity and name)
for the dock.

## Pending trail, Create and Cancel

A released stroke stays pending until Create (`TrailStrokeToolSystem.Pending.cs`). The struct carries `pending` (a trail waits) and
`pendingBlock`: why Create is off, as a `TrailRules` refusal key or "REFUSE_MONEY", or "" when it may go. `setDrawRun "create"` and
`setDrawRun "cancel"` (the value is ignored) are the dock's Create and Cancel cells.
