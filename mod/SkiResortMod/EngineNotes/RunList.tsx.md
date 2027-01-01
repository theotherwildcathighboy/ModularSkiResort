# RunList.tsx: what a run row holds and where its actions live

A run row is `div.runRow` with a fixed height of 1.9 em: [fly part | toggles | pen].

- The fly part leads with the fold arrow (`CardMark`) and the state dot (`RunDot`). A click calls `onPick`.
- The toggles are three glyph buttons for groomed, snowmaking and night lights (`rowToggles`). They are always shown.
- The tooltip of the row is the name, the state and the problems. The figures of a trail are not in the tooltip. They are on the
  card of the picked trail (`TrailCard.tsx`, shown by RunPropControls).
- The trash of a cat track or a trail is not in the row. Delete is the last button of the card (`CardButtons` in
  CardRow.tsx).
- Mouse enter on the row or its card (`CardRow`) sends `hoverRun` through `hubState.sendHoverRun`, which drops repeats.

## The card of the picked trail (TrailCard.tsx)

- `trailState` gives each line of a trail a kind: a problem, a lever or a fact. The tooltip of the row shows all of them in one order.
  The card shows problems with the yellow triangle, then the levers. The facts are in the fold All figures.
- `openAs` says where the open state goes. It is a problem, a plain line with a clock, or only the word of the snow bar.
- The slope is one fixed drawing with the numbers of the trail. It is not the side view of the trail. A cat track has a gentler
  drawing without a pitch, because its green comes from the tool and not from the rating.
- The mark on the snow bar is at the share that opens a trail. An open trail has no mark, because it closes at a lower share.
- The bar of the grooming shows what the groomers reach on a night. It is not there when nothing grooms the trail, because a
  problem line gives the reason.
- The star line is there only while the next star asks for more trails. A missing level does not show it, because this trail does not
  help with another level.
