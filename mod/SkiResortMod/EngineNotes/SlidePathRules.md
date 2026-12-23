# SlidePathRules: the slide runs down the slope

The rules the pure file SlidePathRules.cs implements, and what was measured.

## What was wrong

Up to 1.1.3 a slide followed its trail. The corridor for buildings, lifts and roads was the trail's spine. The drawn slide and the cloud
could leave the spine only as far as the trail's edges allowed. Measured on 14 real trails of two cities, angle between the path and the
downhill direction of the ground (slope read over +-12 m):

| Path | Corwen median / 95 % | Old Tappan median / 95 % |
|---|---|---|
| corridor (the spine) | 16 / 59 degrees | 19 / 72 degrees |
| drawn slide and cloud | 16 / 57 degrees | 18 / 69 degrees |
| SlidePathRules.Path | 6 / 20 degrees | 3 / 12 degrees |

- 9 of 14 trails had no room beside the slide, so the course stayed on the spine.
- One trail was drawn uphill. Its slide ran up the mountain.
- On wide trails the course was still 12 to 43 degrees off, because it drifted at most 1.2 m across per meter along.
- The axes were right. Nothing was mirrored.

## The rule

- Start: the higher end of the trail's start zone (Release).
- Direction: each 4 m the direction turns toward the downhill gradient, by grade / TurnM per meter. A steep slope turns it at once. A bench
  or a cat track across the slope is short and flat along the way, so it turns the slide by a few degrees only.
- Slope window +-16 m. A smaller one follows every ripple of the 4 m terrain. A larger one cuts across real valleys.
- Smoothing +-20 m on the walked line. Without it the curved parts are tighter than the slide is wide and the drawn edge folds.
- End: 30 m of ground flatter than 18 %, a rise of 4 m over the lowest point, or the slide's length.
- Everything reads this one path: corridor, roads, tracks, lifts, caught skiers, drawn slide, cloud, saved record.
- Trails: a trail is closed where the debris really reaches it (Span). Other trails than the slide's own can be closed too.

## Saves

SkiTrailSlide keeps the release point, the length and the half width. The path is walked again from the terrain after a load. Debris from
1.0.0 to 1.1.3 has no record. Legacy makes one from the old span: release at the span's upper part, the same length, size 3.
