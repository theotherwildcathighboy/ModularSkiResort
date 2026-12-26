# SkiHazardSystem.Roads: which road, track and path edges a slide leaves debris on (tunnels, snow sheds, bridges)

Decompile-verified against Game.dll 1.7.0f1 (`tools/decompile/1.7.0f1`), except where a line says "unverified".
The pure rules are `HazardWorldRules.cs` (EdgeFate, CountSamples, Bridged) and `SnowShedRules.cs` (UnderShed). The track and path
half is `SkiHazardSystem.Tracks.cs` (FateOf). It uses the same samples, terrain heights and shed bands.

## The test per edge (9 curve samples)

0. **The hit samples.** `HazardWorldRules.HitSamples` asks the slide's own snow (`SlideSnow.Hits`, plan only). A narrow track can cross an
   edge between two samples. Then a sample between the ends moves along the edge to the middle of that crossing. The two ends never move.
   So every test below looks at the part of the road that is hit.
1. **Miss.** No sample in the snow.
2. **Tunnel.** Elevation below 0 at both ends and the composition's Tunnel flag (vanilla's test, NetPollutionSystem.cs:165).
3. **Bridge sample.** A hit sample higher over the terrain than the slide reaches (`HazardWorldRules.ClearanceM`, below). The
   slide runs under it. A bridge sample never counts as under a shed too. A lower deck counts like a road on the ground, and a shed
   on it protects it.
4. **Shed sample (r24).** A hit sample within a shed edge's half width of its spine in plan, and within `SnowShedRules.BandDyM`
   (3 m) of the spine's height there.
5. **Fate.** Every hit sample is a bridge or a shed sample: spared. It is a Shed when any sample needed the shed, else a Bridge.
   Any sample left on the ground: debris. So an abutment edge with one sample on the ground gets debris.

A shed or a bridge over the hit part is enough. By the full half width it had to be much longer. TrailBatch AV-SS1 lays both over the hit
part of 6,966 made edges on 14 real trails. All are spared. By the full width a shed would do on 403 and a bridge on 490.

## Why the terrain under the sample, not Game.Net.Elevation (r46)

- `Game.Net.Elevation.m_Elevation` on an EDGE is the elevation at the edge's MIDDLE, as (left side, right side). It is not (start,
  end). Vanilla reads it that way: `NetCompositionHelpers.GetElevationFlags(start, middle, end, ...)` takes the edge's Elevation as the
  middle (NetCompositionHelpers.cs:1710-1716, CompositionSelectSystem.cs:346-356). The geometry offset lerps x and y at 0.5 to one
  middle value (RaycastJobs.cs:396-400). r42 read the edge's value as (start, end) and widened the shed band by it. That reading was
  wrong, and r46 removed the widening.
- The Elevation value is only a number the net tool set. It does not say what lies under the deck at a sample. The terrain under a
  span can dip far below a blend of the end values. A player can also raise the terrain under a road later.
- `TerrainUtils.SampleHeight` on `TerrainSystem.GetHeightData()` reads `m_CPUHeights`, the CPU copy of the heightmap cascade
  (TerrainSystem.cs:2733-2753). That cascade is the terrain as the game shaped it around the nets:
  - A road on the ground (FlattenTerrain) pulls the terrain to its surface from both sides: sample minus terrain is about 0.
  - An Elevated composition (pillars, from 2 x ElevationLimit = 8 m) sets no upper offset: the terrain under it is not raised
    (TerrainSystem.cs:1555-1561).
  - A Raised side (retaining walls, from ElevationLimit = 4 m) sets no upper offset either (TerrainSystem.cs:1593-1611). The wall
    is mesh, not terrain. A road on 4 m walls reads 4 m and gets debris. A road on 6 m walls reads 6 m and is spared. That is
    honest: the deposit (at most 2.7 m) cannot reach a 6 m deck.
  - A road on terrain the player raised (a berm) reads about 0 there and gets debris.
- ElevationLimit is 4 m for every net prefab (NetInitializeSystem.cs:934).
- No heightmap yet (`isCreated` false): every terrain height is NaN and no sample is a bridge. The slide's bridge line then says
  that the terrain heights were not ready.

## The clearance

`BridgeClearanceM` is 5 m. The deposit's top is AvalancheLookRules.PileMaxM (3.5 m of mound) + BlockMaxHeightM (1.0 m of block),
only at the toe's middle of the largest slide. This is the clearance of sizes 1 to 3. 5 m stays: two logged decks with low samples at 5.1 m are spared (r58). ResortBatch
AV-D6 reads the two look constants from the source. It keeps the clearance over their sum and under 8 m.

Sizes 4 and 5 also hit decks (`AvalancheSizeRules.DeckReachM`): up to 12 m for size 4 and up to 22 m for size 5. This is the front, not the
cloud over it, which stands higher. The numbers are a design choice, not a measurement. The deck's underside is 2 m under the road (vanilla
elevated roads). So the front is 10 m and 20 m high, one and two steps of the road tool's elevation.

The front has no height near the start of the slide and at its very end, where only a size 1 slide arrives. `DeckReach` asks
`SlideSnow.Arrives` for that, the rule of the avalanche map on the slide's own snow. The map's own test for a raised edge is `HazardWorldRules.DeckTally`.
ResortBatch AV-D18 compares the two on 20,000 made edges.

A deck that is hit gets the same as a road on the ground: wear 10 on its lanes, half speed on tracks. Nothing destroys a bridge.

## Logs

- One `Hazard [bridge]` line per slide (roads, tracks and paths together): the count per kind, the first edge and its lowest bridge
  sample's height over the terrain. A second line counts the decks that a large slide hit. Per-edge lines stay for tunnels and sheds on roads and tracks.
- The `Hazard [cost]` counters: roads `bridges`, tracks `bridges`, paths `bridges`.

## Open (in game, unverified)

- Is the CPU heightmap under a long span current right after the bridge is built? The cascade readback is asynchronous. A slide
  comes hours after a build, so this should not matter.
- The debris look (the pile mesh) still lies on the terrain under a bridge, also when the slide hit the deck. The
  deck then has its own thin snow (DeckSnowRules.md).

## Load sweep as a job (r239)

The track sweep of a load (SkiHazardSystem.Tracks.cs) walks every road, train and tram edge of the city.
Through EntityManager, each read was a sync point (35 to 46 ms in the first update of a huge 4-core city load, perf-r238).
Now `TrackSweepBurst.Job` walks the edges on `Dependency`. The next update writes the lanes that the job listed (none on almost every load).
TrackSweepBurst is a fallback owner. When a game patch resizes one of its structs, the managed walk runs.
The `Hazard [cost]` line names the walk.
