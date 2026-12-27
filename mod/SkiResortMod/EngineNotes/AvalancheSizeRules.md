# AvalancheSizeRules: sizes 1 to 5 on trails

The rules the pure file AvalancheSizeRules.cs implements. The scale follows the European avalanche size scale (EAWS): 1 is a sluff that
buries nobody, 5 reaches the valley. The numbers are the 1.2 avalanche study's table.

| Size | Share | Runout | Width | Buildings | Lifts, roads | Clear with / without patrol | Pile | Cloud |
|---|---|---|---|---|---|---|---|---|
| 1 | 50 % | 60 m | 15 m | 0 | none | 2 / 2 h | 0.6 m | none |
| 2 | 30 % | 120 m | 25 m | 0 | yes | 6 / 12 h | 1.2 m | yes |
| 3 | 15 % | 250 m | 40 m | 1 | yes | 12 / 36 h | 1.5 to 3.5 m | yes |
| 4 | 4 % | 450 m | 60 m | 3 | yes | 24 / 48 h | 3.5 m | yes |
| 5 | 1 % | 800 m | 90 m | 5 | yes | 48 / 72 h | 3.5 m | yes |

- The runout counts from 30 m below the release point. The width is the deposit's. A slide is at most 1.25 times as wide as the trail at its
  release, because the forest holds the snow beside it.
- Roll: share x odds^(size - 1). Odds run from 0.6 to 1.8 with the danger and the snow load (`SlopeLoadRules.SizeLoad`), to 2.1 above a high load. At danger and load 0.45 the sizes come
  53 / 30 / 13 / 3 / 1 %, at 1.0 they come 27 / 29 / 26 / 12 / 6 %.
- Slope cap: a size needs a path longer than the next smaller size runs. Sizes 2 / 3 / 4 / 5 also need 25 / 50 / 100 / 180 m of drop.
  Ten of 14 real trails carry a size 4.
- Height: the pile (3.5 m) and its blocks (1 m) stay under the 5 m bridge clearance. Large slides grow in length and width.
- Bridges: the front of a size 4 slide hits decks up to 12 m high, size 5 up to 22 m. Smaller slides pass below (SkiHazardSystem.Roads.md).
- What a slide destroys: only the resort's own buildings (HazardSlideRules.FateOf). With "Avalanches can injure people" off, a building
  with people inside stays too.
- Words: minor, small, medium, large, historic (`AVALANCHE_SIZE` in LocaleEN.cs, `AvalancheSize.tsx`). The hub shows "Large (size 4)".
- Snow: `AvalancheLookRules.VolumeM3` = deposit length x slide width x 0.4 of the pile's height. A size has up to 88 / 589 / 5,454 / 12,698 / 29,069 m³. The records compare
  avalanches by it. On slopes of one width the larger size always has more snow. On a narrow trail a size 5 can have less than a size 4 on a
  wide one, because the trail caps the width. `TrailBatch` AV-SW7 checks it against the drawn piles.
- Saved: SkiTrailSlide.m_Size. Debris of 1.0.0 to 1.1.3 has no record and reads as size 3.
