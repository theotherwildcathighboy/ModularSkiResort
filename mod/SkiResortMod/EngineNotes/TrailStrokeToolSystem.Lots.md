# TrailStrokeToolSystem.Lots: which building lots the trail tool reads, when, and what a readout pays

This partial of `TrailStrokeToolSystem` reads the lots of our resort buildings and marks a readout whose corridor crosses one. The pure
crossing rule is `TrailLotRules` (see `TrailLotRules.md`). `TrailTooltipSystem` shows "Crosses the lot of <building>" as a warning line.

## The lots

The lots are every top-level building (no Owner, not Deleted or Temp) whose prefab is one of ours of a building kind, by SkiCatalog
names: lift stations, lodges, the school, patrol buildings, the bus depot and the Welcome Sign. Each is a plan rectangle
(`BuildingData.m_LotSize` x 4 m half extents about the transform, `BuildingUtils.CalculateCorners`) with the building's custom name
(`NameSystem`) or, without one, its prefab name (`Assets.NAME[...]`).

## When they are read

The lots are read at each stroke start: one scan of the city's buildings, timed, with a "Trail tool [lots]" log line when the count
changes. The list is kept while the tool stays open, because no building of ours can be placed, moved or removed while the trail tool is
the active tool. A readout (a drag every LiveEveryFrames frames, or a pending edit) pays only `TrailLotRules.FirstCrossed` over the
cached list.

## A warning, not a refusal

Create builds the trail as drawn, because the player may want a trail past the lodge's yard.
