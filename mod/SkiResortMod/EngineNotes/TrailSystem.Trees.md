# TrailSystem.Trees: the trees a trail fells

The rule of which trees a trail fells is `TrailTreeRules`: pure, and one rule for every tool path. `TrailSystem.Trees.cs` is the partial
of `TrailSystem` that does the ECS half for every caller.

## Callers

- Create (the trail tool's stroke, or the dev command `skiResortDev.trail`): the new trail's ring is felled at PostTool, right after the
  entity is made (`TrailSystem.Create`). One tree rule (r247): a graded cat track fells the same way, after its grade (`ApplyCatTracks`).
- Edit (a handle: a node move, the width, an inserted node): the new ring minus the ring before the edit. Nothing is felled on a glade
  trail. A split, a join, a cut, and a kind or feature change move no ground, so they fell nothing.
- The Resort Planner's build (`QuickRunsToolSystem.Trails`) calls `FellTreesIn` for each trail it made, on the frame after.

## The search

The search uses the static tree of `Game.Objects.SearchSystem`, read synchronously (the glade tool's `CensusTrees` idiom,
SearchSystem.cs:421-425). A `TreeBoundsIterator` runs over the ring's bounds, grown by the widest crown reach (`TrailTreeRules.CrownReachM`
of `MaxCrownM`). A trunk outside the ring falls when its grown crown hangs over the skied width. The crown is the radius from the lift
corridor's `GrowthScaleData`.

A tree that stands outside the city beside the trail stays, its crown over the trail or not (`CityLand`). Inside the trail's ring it falls.

The filter is the planner's: a Tree, with no Owner (sub-objects stay), not Deleted, not Temp, and with a Transform.

## Rocks

A groomed trail and a cat track also clear the map's own rocks (`TrailRules.ClearsRocks`), by the same ring, reach and edit rule. A natural trail
and a bowl keep them: the skiers go around (`SkierClearSystem`). A natural trail that becomes groomed clears its rocks then (`SetFeatures`, trees untouched).
A map rock is Static, is no Tree and has no Owner. It has the map maker's `Native` tag. Its prefab's geometry is `Overridable`: the game hides
such an object under a road. A rock that the player placed in the game has no `Native` tag and stays. The undo puts the rock back, with the tag, unless a groomed trail lies there now.

## The end state

The end state is the bulldozer's (`RunAreaEmit.DeleteLikeBulldozer`): plain Deleted, with the structural changes after the read. Nothing is
billed. The system never writes the terrain.

## Undo

`FellTreesIn` notes each tree in the list its caller gives it (`FelledTree`: prefab, transform, `Tree`, seed, elevation and the glade
member). `TrailSystem` gives the list of the undo step. The undo creates them again from the prefab's archetype (`StandTreesUp`), with their age and state. That is how the game creates a planted tree. The entity is
new, so nothing that pointed at the old one finds it. A tree stays away when a trail, a road, a building or another object stands on its place
now (`TrailTreeRules.Taken`, `Occupied`). The list is not saved, like the undo itself.

- **Glade trees.** A cut deletes the glade trees of its section. A delete leaves them to `SkiGladeCleanupSystem`, which deletes them with the trail in the
  same frame. Both note them first (`KeepOwnTrees`), so their undo plants them again.
- **Chains.** The undo of a delete makes a new trail entity. The noted trees of that step and of every older step follow it (`Follow`, from `Remap`).
  Without that a tree would belong to a dead trail, and the trail's own ring would keep it away.
- **Other callers.** The Resort Planner's build passes no list, so its trees stay felled. It can use the same three calls: a `List<FelledTree>` as
  the last argument of `FellTreesIn`, and `StandTreesUp(list)` when its trails are tagged Deleted and `Version` moved.
