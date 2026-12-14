# TrailLotRules: how the trail tool decides that a stroke crosses a resort building's lot

`TrailLotRules` drives the trail tool's lot warning. A stroke or a pending trail can have a corridor that crosses the lot of one of our
resort buildings. These are a lodge, a lift station, the school, a patrol building, the bus depot and the Welcome Sign. The draw readout
then says so and names the building. It is a warning, never a refusal: Create still builds the trail, in the spirit of vanilla's warning
tint. Tests: tests/TrailBatch (TB-LOT*).

## The lot

A lot is the building's plan rectangle: the transform's position, its yaw axes and `BuildingData.m_LotSize` x 4 m half extents
(`BuildingUtils.CalculateCorners`, Game.Buildings/BuildingUtils.cs:152-165 in the 1.7.0f1 decompile).

## Crossed

A lot is crossed when some spine segment comes nearer to the rectangle than its half width less LotGraceM. So a corridor that only grazes
the lot's edge says nothing, while a spine through the lot always counts.

A lift station's lot does not count when a stroke end lies within StationEndM of it, because a trail meets its lift there. The start
snaps to the top station and the end to the bottom one (`TrailEditRules.SnapLiftM`). The base apron runs the end out to the station.

The first lot is the one the stroke reaches first from its start. Count is every lot crossed.

## Cost

The rule costs one bounds test per lot, then segments x the candidate lots inside the stroke's bounds, with one tiny array per call. The
caller caches the lots (`TrailStrokeToolSystem.Lots.cs` reads them at each stroke start). So a readout during a drag pays only this.
