# BuildingLightRules: how many night windows each resort building lights, and when

`BuildingLightRules` holds the pure rules of the resort buildings' lit night windows. It is linked into tests/BuildingBatch.
`SkiBuildingLightsSystem` applies them. EngineNotes/SkiBuildingLightsSystem.md says how its presence write reaches the renderer. Engine
citations are `File.cs:line` against the Game.dll decompile 1.7.0f1.

## The renderer's rule

A `_Win` room lights when a hash of (room, the instance's saved random) is below y = (0.2 + presence x 0.8 / 255) x lightFactor
(Game.Rendering/BatchDataHelpers.cs:59-66). The room rule is proven in game. Vanilla presence counts staff only. So a staffed lodge sits at
y 0.75-0.95 all night. A building with no workplace sits at 0.2 for life. `SkiBuildingLightsSystem` writes `CitizenPresence.m_Presence`
from these rules instead. It writes it on our lodges, school, patrol buildings, lift stations, grooming shed and pump house.

## Per building kind

- **Lodge.** It is open from the claim start (05:00) to the area's lift close, plus a dining tail of `TailHours`. Then `Busy(inside, seats)`
  gives y 0.4-1.0 with the guests inside. The guest count is vanilla's own LocationVisitor count. After that, a `RampHours` ramp goes down
  to `NightFloor` (y 0.25, a few rooms). The roadless hut and the summit lodge are capped at `RoadlessCap` (y 0.7). That keeps them
  modest. A closed lodge stays at `NightFloor`. Closed means off-season or switched off.
- **Ski school.** `SchoolOpen` applies from the lifts' opening to their close. After that the value is 0 (y 0.2).
- **Patrol HQ and hut.** `Patrol` applies all night, because patrol is on duty. The one-room hut lights on every instance, not on 1 in 5.
  Switched off: `NightFloor`.
- **Grooming shed and pump house.** `Operations` applies at every hour and in every season: all windows are lit, because their crews work at
  night. They have no sign link, so no area's hours or season reach them. Switched off: `NightFloor`.
- **Lift station.** `StationOpen` applies while its lift runs. The window is from `StationLeadHours` before the lifts open to
  `StationTailHours` after the area's lift close. The value is 0 (y 0.2, vanilla's floor) after hours or when the lift is closed. The
  player, the season, no power or its area can close the lift. A station has no Workplace. So vanilla would leave it at y 0.2 for life.
  The halls would read dark at dusk while the chairs still run.

## No gameplay effect

Presence feeds nothing but the renderer. Its only readers are BatchDataHelpers and an Editor panel. So these rules change no gameplay.
