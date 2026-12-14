# TrailSystem.Trees: the trees a trail fells

The rule of which trees a trail fells is `TrailTreeRules`: pure, and one rule for every tool path. `TrailSystem.Trees.cs` is the partial
of `TrailSystem` that does the ECS half for every caller.

## Callers

- Create (the trail tool's stroke, or the dev command `skiResortDev.trail`): the new trail's ring is felled at PostTool, right after the
  entity is made (`TrailSystem.Create`, `fell = true`). The cat track tool queues its trails with `fell = false`, because its grade
  already cleared its flat top (`CatTrackGradeToolSystem.ClearTrees`: the top width plus its margin, crossed runs kept).
- Edit (a handle: a node move, the width, an inserted node): the new ring minus the ring before the edit. Nothing is felled on a glade
  trail. A split, a join, a cut, and a kind or feature change move no ground, so they fell nothing.
- The Resort Planner's build (`QuickRunsToolSystem.Trails`) calls `FellTreesIn` for each trail it made, on the frame after.

## The search

The search uses the static tree of `Game.Objects.SearchSystem`, read synchronously (the glade tool's `CensusTrees` idiom,
SearchSystem.cs:421-425). A `TreeBoundsIterator` runs over the ring's bounds, grown by the widest crown reach (`TrailTreeRules.CrownReachM`
of `MaxCrownM`). A trunk outside the ring falls when its grown crown hangs over the skied width. The crown is the radius from the lift
corridor's `GrowthScaleData`.

The filter is the planner's: a Tree, with no Owner (sub-objects stay), not Deleted, not Temp, and with a Transform.

## The end state

The end state is the bulldozer's (`RunAreaEmit.DeleteLikeBulldozer`): plain Deleted, with the structural changes after the read. Felled
trees stay felled on Undo and on a delete, and nothing is billed. The system never writes the terrain.
