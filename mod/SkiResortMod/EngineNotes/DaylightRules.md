# DaylightRules, SkiDaylightSystem

Trails without lights run from sunrise (never before 09:00) to sunset (never after 22:00). Lit trails run to 22:00.

## The sun

- `PlanetarySystem.OnUpdate` places the sun with `SunMoonData.GetLimitedSunPosition(date, latitude, longitude, limit)`. The limit
  only lowers a high sun, so the height near the horizon is the plain one.
- `SunMoonData.GetSunTimes` solves sunrise and sunset at -0.833 degrees. It is an instance method behind the system, so
  `DaylightRules.OnDate` repeats its math. The test table comes from the other formula (`GetSunPosition`), stepped to the crossing.
- `PlanetarySystem.CreateDateTime`: UTC = the city's clock less 12 h x longitude / 180.
- Latitude and longitude come from the map's climate (`ClimateSystem.PostDeserialize`).
- One game day is 1 / `daysPerYear` of the calendar year: a month with the vanilla 12. The date moves on during the day. In February at
  47 degrees north the sun sets about half an hour later than on the date at midnight. So `OfGameDay` solves each time at its own date.
- With the option "Day/night visuals" off the game pins the sun. The clock decides then: 07:00 to 16:30.

## Dark is a filter, not a state of the trail

- The trail's open flag, the run graph, the score, the bill and the counts of the simulation do not change at dusk. No graph pass runs at dusk.
- Only the hub's marks and its count of open trails change (hubRules `trailStateShown`). A trail closed for the night has the closed ring in the Trails list. On the plan
  of the trail map it is hollow. The ground colors show the difficulty alone, and the painted map and the poster show no state.
- The hub counts the open unlit trails as closed (`RunsClosed`) while the lit lifts run on. The score's own counts stay.
- Avalanche control names its end only when the trail takes skiers then (`ControlWordsOf`). A control up to the trail's close has no time.
  At night it says nothing, unless it lasts past the morning's opening. A waiting lift says the most any of its trails can (`ControlAtLift`).
  When unlit trails open at a late sunrise before a lit trail's control ends, the lift names the sunrise.
- Boarding: `SkiCarrierSystem.PublishTopBlocked` sums the unlit trails of each top over the same reach as the top block. A lift with open
  trails that are all unlit is in `SkiRiderSystem.m_TopUnlit`. In the evening it reads `ClosedForRiders` (reason `Dark`, 8). The line pass
  moves its line inside the release and visibility budgets. It is never in the top block: that rule takes riders off the chairs.
- A trail reached from the top by a ski way is not counted at that top. A lift with only an unlit ski way at its top closes at sunset.
- Route: in the dark a skier takes a lit way when one leads to a lift. Without one it takes the dark trail: whoever is up skis down.
- Before sunrise (`DarkPhase.Morning`, only where the sun rises after 09:00) the line waits, as for a timed opening.
- Patrollers ignore the dark. The sweep runs once, at the area's final close. A resting lift starts again for a patroller in its line.

## The ski day

- An area without an open lit trail closes at sunset: claims, deadlines, last ride, station lights and the groomers' start move with it.
- A sun that does not rise: unlit trails stay closed, lit trails run 09:00 to 22:00.
- After sunset the runs' capacity counts the lit trails only. Outside the lift hours it counts all, because that is what opens next.
- The avalanche's daytime window keeps its fixed clock, 09:00 to 16:30 (`HazardWorldRules`).
