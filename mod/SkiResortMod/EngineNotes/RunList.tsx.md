# RunList.tsx: what a run row holds and where its actions live

A run row is `div.runRow` with a fixed height of 1.9 em: [fly part | toggles | pen].

- The fly part leads with the state dot (`RunDot`). A click calls `onPick`.
- The toggles are three glyph buttons (groomed, snowmaking, night lights; `rowToggles`). They are always shown.
- The row's tooltip is the name, the state and the problems. The trail's stats are the picked trail's detail (`TrailStats`, shown by
  RunPropControls), not the tooltip.
- The trash of a cat track or a trail is not in the row: it lives in the context area once the run is picked (`TrashButton` in
  parts.tsx).
- Mouse enter sends `hoverRun` through `hubState.sendHoverRun`, which drops repeats.
