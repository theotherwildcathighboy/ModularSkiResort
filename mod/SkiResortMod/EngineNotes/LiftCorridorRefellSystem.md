# LiftCorridorRefellSystem: how the lift tree corridor is applied to lines in older saves

A line section fells the trees of its corridor when it is built or redone (`LiftLineToolSystem.Trees.cs`, with the vanilla bulldoze
definition in the same emission). A line in an older save may have been built before the corridor rule, the grown-crown rule or the
station-footprint rule. Such a line kept its trees, and its chairs and cabins rode through the crowns. Once per load, in Game mode,
`LiftCorridorRefellSystem` applies the same rule to every built line (`LiftTreeCorridor.Refell`). See LiftTreeCorridor.md for the
corridor itself.

## What the corridor covers

- The line edges, with their rope heights. This is the build's height exemption: a tree well under the carriers stands.
- Each station end's own stub edges, in plan.
- The station footprints at the line ends, with no height exemption.

The widths are the same as at a build (`LiftTreeCorridor.WidthM`): fixed grip 11.4 m, detachable 13.6 m, gondola 14.6 m, tram 20.8 m.
Any crown that reaches within `CrownClearM` of the carrier envelope is added.

## How a tree is felled

The system puts `Deleted` on the tree, the way vanilla's apply deletes the original of a bulldoze definition
(Game.Tools/ApplyObjectsSystem.cs:512-531 Delete: `AddComponent<Deleted>(temp.m_Original)`, decompile 1.7.0f1).

It fells trees only: a `TreeData` prefab with no Owner (never a building's or a net's own tree), not burning, not deleted. This is the
build's filter, `LiftLineToolSystem.FellableTree`. Props and buildings never fall. There is no refund and no cost: the trees are old, and
a bulldoze refunds only a Recent one.

The system is idempotent: a felled tree is not in the next save, so the next load finds the corridors clear and logs 0.

## Scheduling

The system runs at UpdateAt Modification4B (`Mod.cs`, beside `ParkFeatureSystem`). A Deleted tag set there reaches Modification5, where
`Objects.SearchSystem` takes the tree out of its static search tree, before `CleanUpSystem` destroys it. A tag set at UIUpdate or later
would have the tree destroyed while it is still in the search tree (gate check-ui-phase-deletes).

All felled trees get one batched `EntityManager.AddComponent`, so there is one structural change. The system waits `WaitFrames` after the
load, because the static search tree fills on the first frames (Objects/SearchSystem.cs GetLoaded). It also waits for the prefab catalog
to resolve the line prefabs. The search tree is read synchronously, with the writer dependencies completed (the glade census idiom,
SearchSystem.cs:421-425). The system has no anchor to a vanilla system.

## Logs

One "Lift [trees]" line per load says what fell, or that nothing did. One "!!!" line is written on an exception, and the system is then
off until the next load.
