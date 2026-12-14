# SkiPaceRules: a skier's pace over the day, and the research behind the numbers

`SkiPaceRules` holds the pure rules of a skier's pace over the day: what a lap costs on the game clock, by ability. Tests:
tests/LiftBatch `PaceTests` and the day simulation `PaceSimTests`. Pure file: System, Unity.Mathematics, `SkiCarrierRules` and
`SkiLiftDayRules` (Burst-safe scalar members).

## Two clocks

Two clocks run in the mod. Everything a player can see moves in real time. A chair, a cabin and a skier on a trail move their meters per
second per 60 simulation frames. That is the mover's clock. The day clock runs about `ClockRatio` (19.8) times faster. A game day is
262,144 frames, so a game hour is only about 182 s of movement. A visible lap (line, ride, ski-down) therefore costs game hours. With the
strict lap rules, a day skier does only 1.4-3.7 laps.

## The rules

- **Visible** movement is never compressed. A skier the player can see skis at its tier's speed (`SkiCarrierRules.SpeedMps`). The speeds
  are 20, 32, 44 and 50 km/h. The radar studies below measured 19.9, 32.4 and 44.5 km/h for beginners, intermediates and advanced skiers.
  A chair moves at its rope speed.
- **Hidden** movement runs on the game clock. A skier nobody sees takes the time a real skier would take, in game minutes. `HiddenRunFrames`
  gives the run at its tier's mean pace with stops (`MeanRunKmh`). Two hidden moves use it. One is the hidden run down of a lap that no
  ski carrier takes. The other is the hidden glide or transfer at a lift top (`SkiCarrierSystem`, `HiddenRate`).
- **Estimates**: the lap decisions estimate a visible run at the skier's own tier (`VisibleRunFrames`), not at one mixed speed.

## Research

Values marked "est" are estimates.

- Radar speeds by ability:
  - JSAMS Plus 2023: beginner 19.9, intermediate 32.4, advanced 44.5 km/h.
  - PLOS ONE 2015 (416 adults): slow 39, moderate 48, fast 54 km/h.
  - An Alpine radar study of 1,399 skiers: mean 43.4 km/h.
- Mean pace over a run with turns and stops: a smartphone study (Salzburg Research, 31 skiers) split intermediate from advanced at 25 km/h
  average speed. The tiers' `MeanRunKmh` values 12, 20, 27 and 32 sit around it (est).
- A day: Slopes app resort averages are 10-14 runs a day (Palisades Tahoe: 10 runs, 10,320 ft). In the game the visible ride alone costs
  0.5-3 game hours. So the target is 3-4 laps per day skier.
