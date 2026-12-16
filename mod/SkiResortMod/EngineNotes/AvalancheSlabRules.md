# AvalancheSlabRules: the slide's proportions and course

The rules the pure file AvalancheSlabRules.cs implements.

```
The slide's proportions and its course across the trail. Pure: System + Unity.Mathematics, linked into tests/ResortBatch (AV-L1..L4)
and tests/TrailBatch (through AvalancheLookRules).

Why: the look (AvalancheLookRules) lays a slide in the trail's spine frame. A slab that takes a share of the trail's room is, on a wide
natural trail (Steep Gullies: 278 m wide), a band about 230 m wide and 47 m long across the slope, and a track along a spine that
traverses the slope. A slide reads as one only when it is long and narrow and runs down the fall line.

  Width     the slab and track at most WidthMaxM wide and at most 1 / LengthPerWidth of the slide's length (crown to toe); the deposit
            fans to DepositFan of that. Real proportions: human-triggered slab avalanches, median width 50 m, median overall length
            150 m, "roughly three times the width" (Schweizer and Luetschg, ISSW 2000, N = 611; quartiles of the width 29-100 m). So the
            widest part is at most 0.4 of the length (MinAspect 2.5 with the fan).
  Length    a controlled release runs at least ControlLengthM crown to toe when the trail allows (the median overall length above;
            EAWS size 2 "medium": 50-200 m). AvalancheLookRules.ControlRun gives the runout past the start zone for it.
  Course    the slide keeps the trail's frame (the ribbon splits on the look's field, so the look must live in that frame), but its
            center line leaves the spine: at each arc it drifts across by the fall line's slope in the spine frame (across / along of
            the terrain's downhill direction), so in plan the center line runs down the fall line. It starts where the whole course
            is centered on the trail and stays inside the walls (where it would leave, it runs along the wall). CenterLine is that rule
            on samples; the hazard system feeds it terrain gradients (SkiHazardSystem.Look.cs).
  Cloud     the powder cloud runs on the same course: CloudCourse gives its points as (arc, offset) from the crown to the toe on the
            center line, so the cloud and the slide never part (a cloud on its own fall line from the spine ran up to 58 m beside it).
Why not a frame turned to the terrain gradient: the ribbon, the curb and the pile all read the slide in arc / offset; a center line in
that frame changes one function's input (Distance and Edge read the offset from the center), a second frame would change all three.
```
