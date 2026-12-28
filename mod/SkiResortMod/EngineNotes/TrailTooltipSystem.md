# TrailTooltipSystem: what the trail tool's mouse tooltip shows and how the readout is laid out

`TrailTooltipSystem` is the trail tool's mouse tooltip. The Cat track mode adds its grade lines
(`TrailTooltipSystem.Grade.cs`, EngineNotes/TrailStrokeToolSystem.Grade.md). In `Mod.cs` it runs
UpdateAfter `TempCostTooltipSystem` at UITooltip. This is load-bearing: `TooltipUISystem` clears the mouse group each frame
(TooltipUISystem.cs:48-55).

## The lines

All lines are LocaleEN keys `SkiResort.Trail.*`. They use the player's units (`DisplayText`).

- Always: the prompt (drawing, a hovered trail, or idle) and the width.
- While drawing (`TrailStrokeToolSystem.Current`): the rating band and the grade that decides it. The stretch is marked on the trail.
- The drop that is left (`TrailProfile.LeftM`), from `ShowLeftM` down. It assumes that the trail goes on as steep as its last
  `LeftEndM`. After this much more drop, the trail rates harder than Keep to. With Keep to at Any, the present rating counts. `RatingBandRules.Budget` holds the rule.
- A trail that is past Keep to says so, and the marked stretch is the reason.
- No line of the Keep to rating leads down from here (`TrailStrokeToolSystem.GuideNoWay`).
- Also while drawing: the length, the drop, and the fee. The fee is the vanilla money row, red when the city cannot pay.
- Also while drawing: the skiers a day and the winter snow shares. The snowmaking share shows only with the dock's Snow guns box on
  (`TrailRules.SnowLineKey`). A cat track has no skiers line (`TrailRules.ReadoutSkiers`). Warnings cover no sign in range and a trail
  that is too short.
- With a trail pending (`TrailStrokeToolSystem.PendingLive`): the same lines for what Create builds. The fee is the total of its pieces.
  These lines show off the built trails, or while one of its handles is dragged. Its refusal (why Create is off) shows as the warning.
- A resort building lot that the corridor crosses (`TrailLotRules`: "Crosses the lot of <building>") is a warning of its own while Create
  may go. It never shows over a refusal.
- On a hovered trail: its name and its rating (the ring rater, the hub band). A pinned band says so. No refund shows, because the tool
  cannot delete a whole trail. The hub's row can.
- The prompt names the handle under the cursor (node, wall, body). While drawing, it also shows the snaps. While a handle is dragged, it
  shows the new width and the fee of the edit, and why the release would be refused (`DragRefusal`).
- A notice shows for `NoticeSeconds` after a create, delete, undo or refusal (`TrailSystem.NoticeKey`).
- In the tool's area mode (the bowl brush), the lines of `TrailTooltipSystem.Bowls.cs` show instead.

## The readout

The trail tool's readout has ten chips, with the refusal in the middle and "Draw a trail" over the pending readout. The tooltip shows
five lines at most in every mode (`TooltipFlipRules.Cap`). The last lines go first, but never the price. A warning or a refusal leads (`TooltipFlipRules.WarningsFirst`). The width joins the size line, the skiers join the snow
line, and both snaps share one line. No prompt shows over a readout. The notice, and a refusal that is the same as a warning, show once.

The system collects the lines first. `AddMouseTooltip` here hides the base tooltip. The lines go to the mouse group. Near the screen's
bottom they go to an own group instead, which grows upward from just above the cursor (`TooltipFlipRules.Above`). The snow line's tooltip
(`SkiSnowLineTooltipSystem`) stays off while the readout shows (`ReadoutShown`).
