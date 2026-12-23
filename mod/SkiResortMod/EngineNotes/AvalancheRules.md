# AvalancheRules: the avalanche danger model of one trail and how it closes the trail

`AvalancheRules` computes the avalanche danger H of one trail every game hour. It also decides whether the trail is open. The file is
pure. It uses System, Unity.Mathematics, the snow-hour rule of `SkiDayRules` and the trail kinds of `HazardRules` (mirrored from
`TrailRules`). The season replay in tests/ResortBatch (AV-1..AV-12, one replay per fixture climate) tunes and checks the numbers below.

## The danger terms

- Start zone: the trail's steepest `TrailRules.GradeWindowM` window (`TrailProfile.SteepFromM..SteepToM`). The rules read the snow and
  air terms at its mean terrain height StartY.
- Terrain T: `clamp01((grade - 0.45) / 0.30)` times the kind factor. The kind factor is 1.0 for Natural and Bowl, 0.4 for Groomed, and 0
  for cat track and unknown.
- An upper taper models snow that sloughs off very steep faces before a slab builds. 37 to 50 deg keeps 1.0. Above grade 1.19 (50 deg)
  the ramp falls linearly to TaperFloor 0.3 at grade 1.73 (60 deg). It stays there above.
- New snow: the settled 24 h new snow at StartY in cm. An hour snows when `RunSnowRules.MapAddHour` holds (the snow map's own add rule).
  Each such hour adds 0.333 m as fallen, and `RunSnowRules.SettledNewSnowCm` settles the sum. The snow report's 24-hour row and the season
  replay use the same number. 6 snow hours read 66 cm, 12 read 120 cm, 24 read 215 cm.
- Load Wf: `clamp01((new snow - 60) / 200)`.
- Warm Ww: the hours of the last 24 with the air at StartY above freezing + 1 C, only from 60 cm of new snow. The term is
  `0.15 x clamp01(hours / 8)`.
- Danger H: `clamp01(T x clamp01(Wf + Ww) x frequency / 100)`. Only snow after the arm frame counts. So old saves and new trails start
  at 0.
- The game packs a month into a day. So a storm day brings more new snow than a real one, and 60 cm is an ordinary snow day here. The real
  rule of 30 cm for Considerable would read High on almost every winter day.

## Storm scale

Both snow terms read the new snow x StormScale. The scale is 1 unless the year has two big storms. It keeps the second biggest storm at
or under SecondStormCm, 159.5 cm. A T 1.0 trail closes at 160 cm. The two storms lie at least 24 h apart. So only the biggest storm
of a year closes an uncovered steep trail. A longer climate table may hold one such storm per 288 h.

The sweep behind the numbers covered load start 40..80 cm, span 140..220 cm and warm 0..0.25 on all seven fixture climates. The setting
60 / 200 / 0.15 won. It closes at most 1 day on every fixture and controls at most 2 days. Most days stay at Low or Moderate.

## Closing and opening

- Covered by patrol (morning avalanche control): the first pass at or after ControlHour (05:00) of a day decides.
- H >= ControlAt closes the trail until the first chair (09:00) + (1 + 2H) h of that day.
- A rise over ControlAt later that day, with the previous pass under it, closes the trail for RiseCloseHours. This happens once a day and
  not after a morning control.
- Not covered: the trail is closed at H >= CloseAt until H < ReopenAt. The hysteresis often runs into the next day as the 24 h window
  slides on.
- A control closure already decided runs to its end when the coverage goes. So a coverage flicker never wipes a saved control time.
- A trail that becomes covered while risk-closed: patrol takes over, the trail stays closed RiseCloseHours, then it opens.

## Experts' hold

A covered Experts-only trail (double black) opens after the rest when its area's danger word is Considerable or higher. The morning
decision reads the area's danger when it is above the trail's own. The trail then opens ExpertsHoldHours after that control time. At
High or Extreme it stays closed all day, until the night close. An area that reaches Considerable later in the day closes the trail for
RiseCloseHours (the rise closure, once a day). The area's danger is the highest H of its trails that can slide (the hub's word). So a
groomed steep trail does not open with the cruisers on a big storm day.
