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

Each snowing hour adds precipitation x `SnowReportRules.CmPerPrecipHour`. That is the snow map's as-fallen add: 0.6 m per
precipitation hour, the field calibration of the natural snow's settling. So the season total and the depth row read the same snow.
The depth row is that snow settled, less the melt. The season row is never shown under the depth row (`SeasonShownCm`), and the 24-hour row
never over it (`NewShownCm`).
