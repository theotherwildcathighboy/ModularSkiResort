# BuildingLightRules: how many night windows each resort building lights, and when

`BuildingLightRules` holds the pure rules of the resort buildings' lit night windows. It is linked into tests/BuildingBatch.
`SkiBuildingLightsSystem` applies them; how its presence write reaches the renderer is in EngineNotes/SkiBuildingLightsSystem.md.
Engine citations are `File.cs:line` against the Game.dll decompile 1.7.0f1.

## The renderer's rule

A `_Win` room lights when a hash of (room, the instance's saved random) is below y = (0.2 + presence x 0.8 / 255) x lightFactor
(Game.Rendering/BatchDataHelpers.cs:59-66; the room rule is proven in game). Vanilla presence counts staff only, so a staffed lodge sits
at y 0.75-0.95 all night, and a building with no workplace sits at 0.2 for life. `SkiBuildingLightsSystem` writes
`CitizenPresence.m_Presence` on our lodges, school, patrol buildings and lift stations from these rules instead.

## Per building kind

- **Lodge.** Open from the claim start (05:00) to the area's lift close plus a dining tail of `TailHours`: `Busy(inside, seats)` gives
  y 0.4-1.0 with the guests inside (vanilla's own LocationVisitor count). Then a `RampHours` ramp goes down to `NightFloor` (y 0.25, a few
  rooms). The roadless hut and the summit lodge are capped at `RoadlessCap` (y 0.7), which keeps them modest. A closed lodge (off-season,
  switched off) stays at `NightFloor`.
- **Ski school.** `SchoolOpen` from the lifts' opening to their close, 0 after (y 0.2).
- **Patrol HQ and hut.** `Patrol` all night, because patrol is on duty: the one-room hut lights on every instance, not on 1 in 5.
  Switched off: `NightFloor`.
- **Lift station.** `StationOpen` while its lift runs, from `StationLeadHours` before the lifts open to `StationTailHours` after the
  area's lift close. It is 0 (y 0.2, vanilla's floor) when the lift is closed (by the player, the season, no power or its area) or after
  hours. A station has no Workplace, so vanilla would leave it at y 0.2 for life, and the halls would read dark at dusk while the chairs
  still run.

## No gameplay effect

Presence feeds nothing but the renderer (its only readers are BatchDataHelpers and an Editor panel), so these rules change no gameplay.
