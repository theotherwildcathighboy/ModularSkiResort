# SkiSnowReportSystem: where each number of the ski area snow report comes from and when it is rebuilt

The snow report is pull-based like `SnowLineSystem`: the system has Enabled = false and does no per-tick work. The hub's stats rebuild
and the Welcome Sign card (`SkiResortHubUISystem`) call `TryGetReport` for a sign. Nothing is saved: every number is rebuilt from the
date, the climate and the live snow map.

## Elevations

The base and summit are the lowest and highest outline node of the sign's bound runs. Cat tracks are excluded, as in the hub's vertical
rule. The elevations are cached per catalog Revision.

## Temperature now

`SnowLineSystem.GetLocalTemperature` at each elevation.

## Snowfall now

`SnowReportRules.SnowNowOf` gives one word for each end of the area. It reads the live `ClimateSystem.precipitation` and the air at the
node. The value runs from 0 to 1: `ClimatePrefab.LoopCurve` limits the curve to that range (1.7.0f1). A weather override counts too.

Where the map adds no snow (rain, warm air, precipitation under 0.02) the word is None. Light goes up to 0.15 and Steady up to 0.35.
Heavy starts at `StormRules.MinPrecip`, the least a storm hold needs.

These limits come from the test climates (ResortBatch fixtures). In five of the seven, the median snowing hour is 0.15 to 0.20 and the
highest value is 0.45 to 0.67. The high mountain climate reaches 0.88. So a scale of thirds over 0 to 1 would almost never say Heavy.

## Depth

`SkiSnowInjectionSystem.TrySampleDepthM` at each node, from the newest snapshot (the report does no readback of its own). The as-fallen
map depth is settled like a trail's natural snow (`RunSnowRules.SettleStepM`), with a runtime state per sign and node. The first read
starts at SettleStartM. The depth is -1 without a snapshot.

## Snowfall

The windows are the last 24 game hours and the season. There is no "7 days" row: a game day moves the calendar by a month, so seven
days outlast any winter.

The last 24 hours and the season come from `SnowReportRules` over one climate sample per hour of the year. The system refills the
samples at the first read of a load and at a game year roll. A climate change or a new day count also refills them. That follows the `SkiDaySystem` powder-year
rule: 24 x days `SampleClimate` calls.

Each snowing hour adds a FLAT `SnowReportRules.CmPerSnowHour` (33.3 cm), whatever the precipitation. An hour snows when
`RunSnowRules.MapAddHour` holds: precipitation at the map's add threshold and the lapsed air at or under the map's add cut. That is the snow map's as-fallen add,
`RunSnowRules.MapAddPerPrecipHourM` (via `RunSnowRules.MapAddM`), the one rate every season simulation uses too. So the season total
and the depth row read the same snow. The depth row is that snow settled, less the melt. The season row shows the snow as fallen and
is never shown under the depth row (`SeasonShownCm`).

The rate is measured with the test bridge on a winter save (r209, r213):
- The map is read on a 25-point grid of open ground, more than 150 m from any trail.
- The start is bare ground (the bridge's summer op). The climate is forced per hour. The wind is forced to 0.
- r213, sim speed 1 (one game hour = 10,922.7 frames), four hours back to back:
  - precipitation 0.5 at -10 C: 0.3326 m.
  - precipitation 1 at -2 C: 0.3335 m.
  - precipitation 1 at -10 C: 0.3332 m.
  - precipitation 0.15 at -10 C: 0.3340 m.
  - The mean is 0.3333. The add does not scale with precipitation. It does not depend on the temperature below freezing. It is a flat add per hour that snows.
- r209, precipitation 1, -10 C: sim speed 8 gave 0.333 m per game hour, linear from 0 to 5.6 m. It does not slow toward the 8 m cap.
- r209 at speed 1 read 0.352 m in its first hour and 0.349-0.353 in later "hours". Those samples are 11,400-11,540 frames apart.
  That is 1.05 game hours (the dateTime stamps step 63 minutes). Per game hour it is 0.333 as well.
  So the earlier 5 % between the speeds was the frame count of the sample, not the speed.
The constant is 0.333 m (r213's four reads span 0.3326-0.3340, 1/3 within 0.3 %).

The threshold. SnowSystem.cs:487 (1.7.0f1) returns before the wind-transfer kernel (`SnowTransfer`) in two cases:
- The precipitation is under 0.1.
- The air at the terrain base height is above freezing.

That line does not gate the add. `AddSnow` (SnowSystem.cs:455-481) has no C# gate, and the add kernel is compiled HLSL that is not in the decompile.
The add's own rule is therefore measured with the test bridge (bare ground, wind 0, climate forced per hour, 25-point grid, per game hour):
- Air -0.5 C. Precipitation 0.10 adds 0.335 m, 0.09 adds 0.333, 0.03 adds 0.333. 0.005 and 0 add nothing.
- Precipitation 0.5. Air -0.1, 0 and +0.1 C add 0.334, 0.333 and 0.334 m. +0.5 C melts 0.334 m, the same melt with precipitation 0.
So the add needs precipitation above a threshold in (0.005, 0.03]. The air test passes at +0.1 C and fails at +0.5 C.
The r217 reads fixed the precipitation edge to (0.005, 0.03]. The code uses `RunSnowRules.MapAddPrecipMin` 0.02, a value inside that bracket. The exact edge is UNVERIFIED.
The air cut is measured at the local lapsed air, not at the forced climate temperature. r217 and r220 name the same 25-point grid. r217 did not record its height, so the same terrain is assumed.
The mean terrain is 566.6 m, the climate base height 530.75 m and the lapse 0.01 C per m. So lapsed air = climate temperature - 0.358 C. r220 bare-ground hours at precipitation 0.02:
- Climate -0.5 / +0.2 / +0.3 C (lapsed air -0.86 / -0.16 / -0.06 C) add the full 0.333 m per hour.
- Climate +0.35 C (lapsed air -0.01 C) adds 0.240 m, a partial hour. The cause is UNVERIFIED: likely the air drifting across 0 C within the hour.
- Climate +0.4 C (lapsed air +0.04 C) adds nothing.
So the edge lies at lapsed air about 0 C, and r217's "+0.1 C adds, +0.5 C melts" fits it (lapsed -0.26 and +0.14 C).
There is no slack: `RunSnowRules.MapAddHour` tests lapsed air at or under freezing (r219's 0.3 C slack was too generous and is gone).
`RunSnowRules.MapAddHour` is the rule. The snow report and every season simulation use it.
The sims melt only above the same cut, because add and melt switch on one cut.
The powder, avalanche and storm rules keep `SkiDayRules.IsSnowHour` (0.1, freezing). They tune fresh snow and danger, not the map's depth.
On the Corwen year at +290 m, the light hours between 0.02 and 0.1 precipitation now count as snowfall.
- The end-of-February season row reads 18.3 m instead of 14.7 m.
- The storm day is 733 cm fell and 232 cm settled, instead of 599 and 179 (ResortBatch SR-SIM INFO lines).
- The map still saturates at 8 m and the depth row at 2.15 m.
An earlier 0.6 m was a fit, not a measurement. A season simulation was tuned until its February map matched the hub's 278-315 in on
Mt Corwen's trails. Those were trail nodes. There the run injection writes made snow into the same texels
(SkiSnowInjectionSystem.cs:1-2). So they read more than snowfall alone. The Corwen year at +290 m has about 13 snowing precipitation
hours from October to February. That is 4.6 m at 0.35. No natural map on Corwen holds more without made snow.

## Season start

The season counts from the first hour of the snow season's first month (`SnowReportRules.SeasonFirstMonthOf`). That is the gun
season's first month, `SnowGunPlumeRules.MonthsBeforeWinter` (2) before the climate's winter. October for a December winter. The pass
season (`SkiClimateCalendar.SeasonFirstMonth`, five months before the winter: July) is a business year. "Counts from July 1" read
wrong on a northern map.

The four climate fixtures are in tests/ResortBatch/fixtures/climate. Read at 0, 500, 1,000 and 1,500 m over the base, only Polar Twin
Mountain snows from July through September. It snows in September at +1,000 m and up (0.34 precipitation hours, 12 cm). The season
row's depth floor (`SeasonShownCm`) covers that. ResortBatch SR-START pins the rule and the Lakeland year.

The 24-hour row shows the new snow settled, with one pure rule: `RunSnowRules.SettledNewSnowCm` of what fell in the last 24 hours.
The avalanche danger and its season replay use the same rule, so the report and the danger speak of the same snow (R278).
6 snow hours read 66 cm, 12 read 120 cm, 18 read 168 cm and 24 read 215 cm. More snow hours never read less.
The row is never shown over the depth row (`NewShownCm`). On young snow it reads under the depth row, because the depth still
holds loose snow. At the vanilla 12-day year, 24 game hours are a calendar month.
The row reads the year table's own hours, sampled at load (climate overrides are not saved). ResortBatch SR-STORM and AV-13 pin it.