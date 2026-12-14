# TrailStrokeToolSystem.Lots: which building lots the trail tool reads, when, and what a readout pays

This partial of `TrailStrokeToolSystem` reads the lots of our resort buildings and marks a readout whose corridor crosses one. The pure
crossing rule is `TrailLotRules` (see `TrailLotRules.md`). `TrailTooltipSystem` shows "Crosses the lot of <building>" as a warning line.

## The lots

The lots are every top-level building (no Owner, not Deleted or Temp) whose prefab is one of ours of a building kind. The SkiCatalog
names give the kinds: lift stations, lodges, the school, patrol buildings, the bus depot and the Welcome Sign. Each lot is a plan
rectangle (`BuildingData.m_LotSize` x 4 m half extents about the transform, `BuildingUtils.CalculateCorners`). It carries the building's
custom name (`NameSystem`) or, without one, its prefab name (`Assets.NAME[...]`).

## When they are read

The system reads the lots at each stroke start. That is one timed scan of the city's buildings. A "Trail tool [lots]" log line follows
when the count changes. The list stays while the tool stays open. No building of ours can be placed, moved or deleted while the trail
tool is the active tool. A readout pays only `TrailLotRules.FirstCrossed` over the cached list. A readout is a drag every LiveEveryFrames
frames, or a pending edit.

## A warning, not a refusal

Create builds the trail as drawn, because the player may want a trail past the lodge's yard.
