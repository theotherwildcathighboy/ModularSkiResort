# LvStubMoveSystem: moving an old fixed-grip base station's LV stub, riser and wires

Once per load, `LvStubMoveSystem` moves the LV stub, the riser and the player's LV wires of each fixed-grip base station that still sits
at the shipped corner (on the loading deck) to the prefab's current corner. The pole, the box and the insulator anchors already stand
there, because they are read live from the prefab. Why the saved parts stay behind: EngineNotes/LvStubMoveRules.md. Engine citations are
`File.cs:line` against the Game.dll decompile 1.7.0f1.

## Per fixed-grip base station

Everything is read from the live prefab rows, so a game whose prefab copy still has the shipped rows moves nothing.

1. **The stub** (`LvStubMoveRules.Classify`). When it is AtShipped, its two nodes, the nodes connected onto its middle and its edge curve
   move by the prefab-local offset turned by the station. Each player edge at a moved node gets its end moved (re-drawn straight when it
   was straight, `LvStubMoveRules.Recurve`) and its new length. The moved nodes, the stub edge, the player edges and their far nodes are
   tagged Updated. `GeometrySystem`, `SubObjectSystem` and `LaneSystem` then rebuild them in this frame. `LaneSystem.FindAnchors` seats
   the wire ends on the insulators of the station (the node's owner, Game.Net/LaneSystem.cs:2494-2507; the anchors are live from the
   prefab, :2424-2470).
2. **The riser.** The station's own LV wire lane that is still at the shipped riser row gets the prefab row's curve
   (`LvStubMoveRules.RiserRowCurve`, the curve LaneSystem would build) and Updated. These are the outputs of LaneSystem's own kept-lane
   path (:4737-4793, :2174-2181). A station without a riser lane keeps none: in a probe, a station Updated at Modification4 built none,
   for a cause not proven, so no pass creates one. The load line counts those stations.

The move is one-time without saved state: a moved stub classifies AtTarget on the next load. There is one log line per Game load.

## How the writes are made

The system writes the way vanilla applies a moved node (Game.Tools/ApplyNetSystem.cs:396-399 Node, :457 Curve, Updated :909), and like
the in-repo precedent `LiftTowerFitSystem.Write` (Node, Curve + m_Length, Updated on the nodes, the edges and both end nodes).

## Scheduling

`UpdateAt<LvStubMoveSystem>(Modification1)` is load-bearing, with no anchor to a vanilla system. Every consumer of the tags runs later in
the same frame (SystemOrder: `SubObjectSystem` Modification2B, `Game.Net.GeometrySystem` and `LaneSystem` Modification4, the search trees
Modification5), and Cleanup wipes Updated at the frame end. `LvServiceBackfillSystem` (Modification4) then finds these wires tagged
already. An exception logs one !!! line with the stack and turns the pass off until the next load.

## Cost

One query over the buildings at the first frame after a load, and a handful of component writes per old fixed-grip base station.
