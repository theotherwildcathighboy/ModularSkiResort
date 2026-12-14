# LiftTreeCorridor: the lift line's tree corridor

A built lift line section fells the trees in its corridor, as real lifts cut one. Pure
rule: `LiftTreeCorridor.cs` (LiftBatch TC-1..TC-6). Tool side: `LiftLineToolSystem.Trees.cs`.

## Why

Before, the lines felled nothing. Vanilla only hides an Overridable tree that collides with an object or net
(`Game.Objects.OverrideSystem`, `ValidationHelpers.cs:691-715`). The moving carriers are Updated every 2 m (ChairPinSystem), so
OverrideSystem re-ran around them. Trees beside the rope hid while a chair passed and came back after it (pop-in). The mod gives
the carriers GeometryFlags.Marker (an empty collision mask) while the lift-line tool is open. So in a tool session the chairs passed
through the crowns without hiding them. Outside a tool session they hid them. Felling the corridor makes both moot: no tree is left
where a carrier sweeps.

## The rule (plan, xz)

- Envelope half width = `GaugeHalfM` (the haul-rope lanes at +-x) + `CarrierHalfWidthM` (carriers.json: tr / dq bench_m / 2, gd8
  max |bounds_lat_m|, tram bounds_lat_half_m. LiftBatch carriers-json drift).
- A tree falls when one of these holds:
  - Its trunk is within envelope + `MarginM` (3 m) of the line.
  - Its crown comes within `CrownClearM` of the envelope. The crown is half the widest xz of the grown tree (GrowthScaleData adult
    and elderly, at most 8 m). `CrownClearM` is 1.15 m: the gondola's 0.63 m swing + 0.5 m.
  - Not ObjectGeometryData.m_Bounds: for a plant those are the CHILD mesh's bounds, halved again (ObjectInitializeSystem.cs:
    1530-1543). A crown from them is about a quarter size. GrowthScaleData holds the full size per growth state (:1580-1584). TC-9.
  - The fell runs only when a section is built. Trees near a section built with the old crown rule stay until it is rebuilt.
- Corridor widths: FG 11.4 m, DQ 13.6 m, gondola 14.6 m, tram 20.8 m. Each width is 2 x (gauge + carrier half width + `MarginM`).
- The line consists of:
  - the planned nodes (ground ends, towers, station stub nodes)
  - each station end's own stub edges (ConnectedEdge at the stub node owned by the station, each curve in 4 pieces)

  The rule uses the distance to the nearest segment, so the ends are round (a
  ground end is covered by the cap). A loose end adds nothing: its edge belongs to the neighboring section.
- Height: see "Height exemption" below. A tree well under the carriers stands.

## Seam into the engine

- Query: `Game.Objects.SearchSystem.GetStaticSearchTree(readOnly: true)`, writer deps completed (the glade census idiom,
  SearchSystem.cs:421-425). `SkiGladeToolSystem.TreeBoundsIterator` (IsTree mask) runs per segment over its bounds + QueryReachM.
- Filter (the glade tool's IsThinnable minus its run-member rule). A tree passes when all of these hold:
  - not Deleted
  - no Owner (a building's or net's own tree. Its delete can block the whole apply, ValidationSystem.cs:920-929)
  - not OnFire
  - a TreeData prefab

  Overridden trees are included.
- Fell: `SkiGladeToolSystem.EmitThinDefinition`, the vanilla bulldoze definition for an unowned static object
  (BulldozeToolSystem.AddEntity :731-751 / :812-875). It emits CreationDefinition{m_Original = tree, Delete} + ObjectDefinition +
  Updated on the tool's ToolOutputBarrier, in the SAME emission as the line's courses.
- Ghost (Edit): GenerateObjectsSystem makes a Temp{Delete} and hides the original (:974-978), so the preview shows the cut. A re-emit
  or a clear shows the originals again (ToolClearSystem.cs:63-113).
- Build: ApplyObjectsSystem adds Deleted to each original (:342-352, 484-504) in the apply frame, with the line. The felling is saved,
  refunded (only a Recent tree) and validated like a vanilla bulldoze. A refused build keeps every tree.
- Cap: 5,000 definitions per build (the glade apply is sized for 4,000-8,000 Temps). Beyond the cap, the tool logs the extra trees as
  left standing.

## Logs

The tool writes these lines:
- `LiftLine [ghost]: preview #n ... ; N tree(s) of the W m corridor shown felled` (the ghost cadence: first 3, then every 25th).
- `LiftLine [trees]: N tree(s) in the W m corridor emitted to fell with the line (S segment(s), K station stub edge(s))` at Build.
- `LiftLine [trees]: felled N tree(s) in a W m corridor (type: rope gauge, carrier half width, margin; segments, stub edges)` the
  frame after the apply (originals gone or Deleted). It writes a WARN when a marked tree still stands (a canceled delete) or the cap
  was hit.

## The tree filler keeps out of the corridor

The Resort Planner's tree filler (QuickRunsToolSystem.Trees.cs, `AddLiftCorridorHoles`) adds one hole per chord of every census lift
row near its region. Each hole is `LiftTreeCorridor.HoleRing`, a rectangle of half width `EnvelopeHalfM` around the chord. The filler's own hole margin
(3 m = `MarginM`) brings it to the trunk test's corridor. Without the holes, the filler planted into a corridor the lift build had cut (seen at a tram).
Any lift type, any census state. Logged once per session: `QuickRuns [trees]: N lift corridor hole(s) ...`.

## Height exemption

A tree falls when its trunk stands within `HalfWidthM` of the rope line. `HalfWidthM` is `GaugeHalfM` (the haul-rope lanes at +-x)
plus `CarrierHalfWidthM` and `MarginM`. A tree also falls when its crown reaches into the carrier envelope. The test for this is: trunk
distance minus crown radius <= `GaugeHalfM + CarrierHalfWidthM + CrownClearM`.

A tree whose top stays `HeightClearM` under the carrier floor stands, whatever its plan distance. The rope height comes from the segment
ends (the net nodes). This is conservative, because the rope lanes sit on or above them. A mid-span sag allowance of `SagShare` x span is
taken off. The carrier floor is `HangM` under the rope. A segment without heights (NaN) keeps the plan-only rule.

## Station footprints

The station ends' footprints fell too (`FellsInFootprint`). A trunk within `FootprintMarginM` of the station building's geometry bounds
falls, and so does a crown that reaches `FootprintCrownClearM` over them. The footprint has no height exemption, so no tree stands through
a station wall.

## The load pass

A line in an older save may have been built before the corridor rule, the grown-crown rule or the footprint rule, and kept its trees.
Once per load, `LiftCorridorRefellSystem` gives every built line the same rule through `Refell`, with the build's height exemption. See
LiftCorridorRefellSystem.md.
