# TrailTreeRules: which trees a trail fells, and why glades, edits and crowns are treated as they are

`TrailTreeRules` is ONE rule for every tool path that makes or moves a trail. These paths are the Resort Planner's build, the trail
tool's stroke and handle edits, and the dev command skiResortDev.trail. The ECS side is `TrailSystem.Trees.cs` (the search, the filter
and the bulldozer's end state). Tests: tests/TrailBatch (TB-TF*) and tests/GladeBatch.

## Footprint

A trunk falls when it stands inside the trail's ring (`RunSourceRules.TrailRing`: the left wall forward, the right wall back, no margin).
The test is an even-odd point in polygon, the same formula as the planner's `GradeRaster.Inside`.

## Crowns

A tree outside the ring falls too when its grown crown reaches more than CrownOverhangM over the skied width. That is, its trunk stands
closer to the ring's edge than crown - CrownOverhangM. The crown comes from `LiftTreeCorridor.CrownFromSizes` (the lift corridor's
GrowthScaleData radius), capped at MaxCrownM. Branch tips over the edge stay, as on a cut trail's natural edge. A crown over the skiers
falls.

The tag, glade and new-ground rules below apply to crowns as to trunks. So a crown that already hung over the ring before an edit stays.
Only new trails and edits fell crowns: a trail already built fells nothing more.

## Tags

A glade or tree-line member of any run (`SkiRunTreeMember`) stays, because it belongs to that glade. A Quick runs filler tree with no run
falls like a wild tree (the planner's rule). Owned trees (sub-objects) never reach the rule, because the ECS filter drops them.

## Glades keep their trees

A trail with glade members of its own is a glade trail. The glade tool counts the wild trees inside a glade trail toward its density
(`SkiGladeCompose`: "now N (wild W, ...)"). It keeps them untagged, so its wild trees are part of the glade. Inside the ring of ANOTHER
live glade trail nothing falls (a trail drawn across a glade). An edit of a glade trail fells nothing at all, because the glade tool sets
that trail's density. The player applies the glade again after a widen.

## Edits fell only on new ground

A trunk inside the ring the trail had before the edit stays. Such a trunk can be a tree the player planted there, a glade's wild tree or
an older trail's stand. A widen or a moved node fells only in the swath the trail gained.

## Cost and undo

Felling is never billed. The planner's fee is `TrailRules.Fee` by plan area, and the bulldozer bills nothing for a tree. The undo of the
step stands its trees up again (EngineNotes/TrailSystem.Trees.md). A delete does not.
