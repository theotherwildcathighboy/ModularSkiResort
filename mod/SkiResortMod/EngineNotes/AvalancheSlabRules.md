# AvalancheSlabRules: the slide's proportions

The rules the pure file AvalancheSlabRules.cs implements.

```
The slide's proportions. Its path down the slope: SlidePathRules.md. Pure: System + Unity.Mathematics, linked into tests/ResortBatch (AV-L1..L4)
and tests/TrailBatch (through AvalancheLookRules).

Why: a slab that takes a share of the trail's room is, on a wide
natural trail (Steep Gullies: 278 m wide), a band about 230 m wide and 47 m long across the slope. A slide reads as one only when it is long and narrow and runs down the fall line.

  Width     the slab and track at most WidthMaxM wide and at most 1 / LengthPerWidth of the slide's length (crown to toe); the deposit
            fans to DepositFan of that. Real proportions: human-triggered slab avalanches, median width 50 m, median overall length
            150 m, "roughly three times the width" (Schweizer and Luetschg, ISSW 2000, N = 611; quartiles of the width 29-100 m). So the
            widest part is at most 0.4 of the length (MinAspect 2.5 with the fan).
  Length    a controlled release runs at least ControlLengthM crown to toe when the trail allows (the median overall length above;
            EAWS size 2 "medium": 50-200 m). AvalancheLookRules.ControlRun gives the runout past the start zone for it.
```
