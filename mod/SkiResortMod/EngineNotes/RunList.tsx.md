# RunList.tsx: what a run row holds and where its actions live

A run row is `div.runRow` with a fixed height of 1.9 em: [fly part | toggles | pen].

- The fly part leads with the state dot (`RunDot`). A click calls `onPick`.
- The toggles are three glyph buttons for groomed, snowmaking and night lights (`rowToggles`). They are always shown.
- The tooltip of the row is the name, the state and the problems. The stats of a trail are not in the tooltip. They are the detail
  of the picked trail (`TrailStats`, shown by RunPropControls).
- The trash of a cat track or a trail is not in the row. Once the run is picked, the trash is in the context area (`TrashButton` in
  parts.tsx).
- Mouse enter sends `hoverRun` through `hubState.sendHoverRun`, which drops repeats.
