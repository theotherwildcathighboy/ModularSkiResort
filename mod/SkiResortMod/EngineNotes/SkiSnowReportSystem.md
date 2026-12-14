# SkiSnowReportSystem: where each number of the ski area snow report comes from and when it is rebuilt

The snow report is pull-based like `SnowLineSystem`: the system has Enabled = false and does no per-tick work. The hub's stats rebuild
and the Welcome Sign card (`SkiResortHubUISystem`) call `TryGetReport` for a sign. Nothing is saved: every number is rebuilt from the
date, the climate and the live snow map.

## Elevations

The base and summit are the lowest and highest outline node of the sign's bound runs. Cat tracks are excluded, as in the hub's vertical
rule. The elevations are cached per catalog Revision.

## Temperature now

`SnowLineSystem.GetLocalTemperature` at each elevation.

## Depth

`SkiSnowInjectionSystem.TrySampleDepthM` at each node, from the newest snapshot (the report does no readback of its own). The as-fallen
map depth is settled like a trail's natural snow (`RunSnowRules.SettleStepM`), with a runtime state per sign and node. The first read
starts at SettleStartM. The depth is -1 without a snapshot.

## Snowfall

The last 24 hours and the season come from `SnowReportRules` over one climate sample per hour of the year. The system refills the
samples at the first read of a load and at a game year roll. A climate change or a new day count also refills them. That follows the `SkiDaySystem` powder-year
rule: 24 x days `SampleClimate` calls.

Each snowing hour adds precipitation x `SnowReportRules.CmPerPrecipHour`. That is the snow map's as-fallen add,
`RunSnowRules.MapAddPerPrecipHourM`, the one rate every season simulation uses too. So the season total and the depth row read the
same snow. The depth row is that snow settled, less the melt. The season row shows the snow as fallen and is never shown under the
depth row (`SeasonShownCm`).

The rate is measured with the test bridge on a winter save:
- The map is read on a 25-point grid of open ground, more than 150 m from any trail.
- The start is bare ground (the bridge's summer op). The climate is forced to -10 C and precipitation 1. The wind is forced to 0.
- Sim speed 1: 0 to 0.354 m in 10,998 frames. That is 0.35 m per game hour (10,922.7 frames).
- Sim speed 8: 0.354 to 5.61 m over 15 more hours. That is 0.333 m per hour, linear. It does not slow toward the 8 m cap.

The 5 % between the speeds is not explained. SnowSystem runs every 4 frames (SnowSystem.cs:226-229). Which dispatches 8x drops is
unverified. The measurement does not pin two things:
- The add's form in precipitation. Linear is assumed. The add is compiled HLSL. The C# call site passes `_Rain` =
  `ClimateSystem.precipitation` (SnowSystem.cs:466).
- Its temperature dependence. The measurement is at -10 C only.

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

The 24-hour row shows the new snow settled, as a snow board cleared once a day would read it (`SettledNewCm`). The value is what fell
times the node's settle ratio now. That ratio is the depth row over the map's as-fallen depth. The row is never shown over the depth row
(`NewShownCm`). It can read more than the depth row rose over the same 24 hours, because the old pack settles under the new snow. At the
vanilla 12-day year, 24 game hours are a calendar month. The Corwen season sim (tests/ResortBatch SR-SIM) reads its storm day at 63 cm settled (181 cm fell).
It peaks at 84 cm. At the end of February the map holds 4.15 m, the depth row 1.25 m and the season row 4.55 m (179 in).
