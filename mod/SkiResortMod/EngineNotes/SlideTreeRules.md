# SlideTreeRules: a large slide breaks trees

The rules are `SlideTreeRules.cs`, the work in the city is `SlideTreeSystem.cs`.

- **Which slides.** Natural slides and large blasts from size 3 on, on trails and across the whole map. A small release breaks nothing.
  With "Avalanches" or the city's natural disasters off, no tree changes.
- **How many.** Size 3 takes 40 % of the trees in its snow, size 4 takes 80 %, size 5 takes 95 %. Two thirds become stumps. One third stays upright,
  dead, most of them at the side of the snow. A child bends and lives.
- **What the game does then.** `TreeGrowthSystem` (UPDATES_PER_DAY 32) grows each dead tree and each stump again in its place. A child comes
  after about 2 months, a trunk (teen) after about 6, an adult after about 12. A deleted tree would never come back, so none is deleted.
- **Which trees.** Trees without an `Owner`: a building, a road and a park own theirs. The game gives no owner to a tree that the player planted by hand, so
  a slide breaks it as it breaks a wild one. A tree whose age the player keeps (`Decoration` on) stays, because
  the game does not grow it.
- **A prefab without a stump mesh** draws nothing until its child grows.
- **The write.** A job in the simulation's own chain sets `Tree.m_State` and `m_Growth`, as `WorkCarAISystem` does for a harvest. `BatchesUpdated` gives the
  tree its new mesh.
- **The forest anchor** counts living trees with a trunk. So a slope is more dangerous after a large slide, for about half a year. It cannot run away: the
  factor never passes 1, the value of a bare slope.
- **A save in the middle of a slide** leaves the trees that the front did not reach yet.
