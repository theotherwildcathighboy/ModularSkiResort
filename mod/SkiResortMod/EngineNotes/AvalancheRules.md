# AvalancheRules: the avalanche danger model of one trail and how it closes the trail

`AvalancheRules` computes, every game hour, the avalanche danger H of one trail and decides whether the trail is open. The file is pure
(System, Unity.Mathematics, the snow-hour rule of `SkiDayRules` and the trail kinds of `HazardRules`, mirrored from `TrailRules`). The
season replay in tests/ResortBatch (AV-1..AV-12, one replay per fixture climate) tunes and checks the numbers below.

## The danger terms

- Start zone: the trail's steepest `TrailRules.GradeWindowM` window (`TrailProfile.SteepFromM..SteepToM`). Its mean terrain height is
  StartY, where the snow and air terms are read.
- Terrain T: `clamp01((grade - 0.45) / 0.30)` times the kind factor (Natural and Bowl 1.0, Groomed 0.4, cat track and unknown 0). An upper
  taper models snow that sloughs off very steep faces before a slab builds. Above grade 1.19 (50 deg) the ramp falls linearly to
  TaperFloor 0.3 at grade 1.73 (60 deg) and stays there. 37 to 50 deg keeps 1.0.
- Load Wf: the 24 h fresh snow at StartY (the snow-hour rule: the precipitation of the hours that snow there),
  `clamp01((fresh - 2.0) / 4.0)`.
- Warm Ww: the hours of the last 24 with the air at StartY above freezing + 1 C, only with fresh >= 2.0: `0.25 x clamp01(hours / 8)`.
  It is tuned on the fixture climates. A weight of 0.5 with fresh >= 1.0 closed an uncovered steep trail on 3 days of a 12-day year at
  +500 m, against a target of at most about 1 day a season.
- Danger H: `clamp01(T x clamp01(Wf + Ww) x frequency / 100)`. Only snow after the arm frame counts, so old saves and new trails start at 0.

## Storm scale

Both snow terms read fresh x StormScale. The scale is 1 up to a year snowfall of 12 at the start zone and 12 / snowfall above it. No
absolute snowfall threshold gives "about 1 day" in both the vanilla fixtures and a snowy high top. The year snowfall is normalized to
288 h (ReferenceYearHours, the 12-day table the reference is fitted to), so a longer climate table does not scale hazards away. The
reference 12 is the only swept value that meets every AV-12 target (ResortBatch AV-S11).

A second-storm guard lowers the scale further, so that the year's second biggest 24 h storm (at least 24 h from the biggest) stays under
SecondStormFresh. That value is the fresh snow that closes a T 1.0 trail, less SecondStormMargin (no ratio pair). The result is that only
the biggest storm of a year closes an uncovered steep trail. Without the guard, the Corwen field year and the game's measured Corwen year
(storms 5.2 and 5.0) closed 2 days.

## Closing and opening

- Covered by patrol (morning avalanche control): the first pass at or after ControlHour (05:00) of a day decides. H >= ControlAt closes
  the trail until the first chair (09:00) + (1 + 2H) h of that day. A rise over ControlAt later that day, with the previous pass under it,
  closes the trail for RiseCloseHours, once a day and not after a morning control.
- Not covered: the trail is closed at H >= CloseAt until H < ReopenAt. The hysteresis often runs into the next day as the 24 h window
  slides on. A control closure already decided runs to its end when the coverage goes, so a coverage flicker never wipes a saved
  control time.
- A trail that becomes covered while risk-closed: patrol takes over, the trail stays closed RiseCloseHours, then opens.

## Experts' hold

A covered Experts-only trail (double black) opens after the rest when its area's danger word is Considerable or higher. The morning
decision reads the area's danger when it is above the trail's own, and the trail opens ExpertsHoldHours after that control time. At High
or Extreme it stays closed all day, until the night close. An area that reaches Considerable later in the day closes the trail for
RiseCloseHours (the rise closure, once a day). The area's danger is the highest H of its trails that can slide (the hub's word), so a
groomed steep trail does not open with the cruisers on a big storm day.
