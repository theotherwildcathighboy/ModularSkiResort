# LvStubMoveRules: why a fixed-grip base station's LV stub needs a move in an old save

`LvStubMoveRules` is the pure half of `LvStubMoveSystem` (see EngineNotes/LvStubMoveSystem.md). Host tests: tests/LiftBatch LS142-*.
Engine citations are `File.cs:line` against the Game.dll decompile 1.7.0f1.

## What moved and what stays behind

The fixed-grip base station has an LV service: the vanilla pole, the ElectricalBox02, the 3 insulator anchors, the riser and the LV stub.
It stands at the front corner, (-0.3, 0, +12) prefab-local from the shipped spot on the loading deck. Meshes and single-point anchor rows
are read live from the prefab. So an old save shows the pole at the new corner at once. Three things are saved entities. They stay at the
shipped corner until something moves them:

- **The LV stub**: two sub-net nodes and one edge that the station owns. Only a new placement builds sub-nets from the prefab rows. A
  move (relocate) copies the old ones at their old local spot. See Game.Tools/ObjectToolBaseSystem.cs:1753-1754, then :1835-1859 and
  :1921-1933.
- **The riser**: a lane entity that the station owns. It is built from its two-point row on Created or Updated only. See
  Game.Net/LaneSystem.cs:9268-9287 (the owner query), :754-765 (the rows) and CreateObjectLane :4558-4648.
- **The player's LV edges that end on a stub node.** Their curve ends at the old node. Their wire lanes sit on the old insulators.

## How the move is written

These rules say which station needs the move and where each moved point goes. The system writes the move the way vanilla applies a
moved node: Game.Tools/ApplyNetSystem.cs:396-399 Node, :457 Curve, and Applied + Updated :909. A lane is re-seated the way
LaneSystem.cs:4737-4793 does it. The kept lane gets the new Curve, then Updated in UpdateLanes :2174-2181.
