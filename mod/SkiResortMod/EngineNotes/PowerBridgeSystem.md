# PowerBridgeSystem: how a base station takes power from a wire or from its road

Engine citations are `File.cs` in the Game.dll decompile baseline 1.7.0f1. EBGS = `Game.Simulation.ElectricityBuildingGraphSystem`.

## One question: where does the power come from

`StationLvRule.Supply` answers it for one base station: a wire, its road, or none. `StationLvStubProbe.TrySupply` reads the facts from the
city. The valves (this system), the icon, the ring, the no-power warning and the hub's lift row all ask there.

- **Wire:** something low-voltage joins the station's stub. A road that touches the stub counts too, because roads carry low voltage.
  When only roads do, a lift without power names the road, not a wire (`TrySupply` with `stubRoad`, `StationLvRule.Cause`).
- **Road:** no wire, and `Building.m_RoadEdge` is in the electricity graph (it has an `ElectricityNodeConnection`). Vanilla looks for that
  road up to 8.4 m from the front of the lot (`RoadConnectionSystem`, `FindRoadConnectionJob`).
- **None:** neither. The station keeps the low-voltage icon.

## What the game does with a consumer

`DispatchElectricitySystem` has two ways to feed a building:

- With an `ElectricityBuildingConnection` it reads the flow of the building's own consumer edge.
- Without one it reads the share of the road edge's sink edge. This is how a house runs.

`ElectricityRoadConnectionGraphSystem` sums the demand of a road edge over the connected buildings **without** an
`ElectricityBuildingConnection`. So a station with a connection and no wire gets nothing: its own graph has no source, and its road leaves
it out. That was the state of every base station at a road.

## The valves

Our stub is a real 3 m marker edge owned by the station. EBGS registers a building only for sub-net nodes that pass
`m_ElectricityValveConnections.HasComponent(subNet) || IsOrphan(subNet)`. `IsOrphan` is false for an owned edge, so a valve decides alone:

- **Wire:** each stub node gets an `ElectricityValveConnection` with a fresh flow node. EBGS then makes the building connection, wires
  transformer, valve and marker, and maintains them. All nodes with `ElectricityConnectionData` get one (the lift stub too). Several
  markers per building are normal in vanilla.
- **Road or none:** no valves. EBGS finds no marker and deletes the building connection (`DeleteBuildingNodes`).

`ElectricityGraphDeleteSystem.DeleteValveNodesJob` removes valves only from nodes without an owner. So this system removes its own the same
way: `Deleted` on the valve flow node and its flow edges, and the component off the net node. The net node keeps its
`ElectricityNodeConnection`: it belongs to the wires, and `ElectricityEdgeGraphSystem` reuses it.

## Two things vanilla does not do here

1. **Wire to road:** EBGS queues the road edge for a new count only when it finds a marker. When it removes the connection it does not. This
   system puts the road edge into `ElectricityRoadConnectionGraphSystem.GetEdgeUpdateQueue`. That queue is read in Modification5, after
   ModificationBarrier4B removed the connection.
2. **Road to wire:** EBGS makes the consumer edge with capacity 0. `AdjustElectricityConsumptionSystem` writes the capacity only when the
   demand changes. A station that ran on its road has its demand already. So this system writes the capacity once, on the next frame
   (`FillConsumers`).

`tests/LiftBatch` SU-2 and SU-3 replay both on a model of the graph.

## When it looks

- On each load, every base station once. An old save with a wire keeps its valves. An old save at a road without a wire loses them, and the
  lift starts to run.
- On a frame where any net of the electricity graph was built, changed or removed. A wire drawn to a stub or bulldozed off it does not tag
  the station.
- On a frame where a station was placed, moved or changed.

A road that comes, goes or loses its power needs no step here: the valves depend on the wire only, and vanilla follows
`Building.m_RoadEdge` itself (`RoadConnectionUpdated`).

A destroyed station keeps the registration it has. A top station has no `Transformer` and no low-voltage stub, so it is never touched.

## Scheduling

`UpdateBefore<PowerBridgeSystem, EBGS>` at Modification4B, which is also after `RoadConnectionSystem`. Our EntityManager writes are immediate,
so EBGS's job sees the valves and the `Updated` tag the same frame. Systems earlier in the frame never see that tag.

## Known limits

- With a wire the road is not used, also when the wire brings nothing. Vanilla buildings with their own connection behave the same.
- The base station's prefab carries a low-voltage node, so vanilla draws no cable from the road to it
  (`RoadConnectionSystem.FindRoadUtilityLanes`, `BuildingFlags.HasLowVoltageNode`).

## Station names

Station names live in the pure `SkiCatalog.cs` (Stations). `SkiPrefabCatalogSystem` resolves them per load. On each Game / Editor load,
`OnGameLoadingComplete` writes a WARN per station prefab not found, a WARN when none resolved, else one Info line that names them.
