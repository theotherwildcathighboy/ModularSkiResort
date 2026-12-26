# PanoramaSystem.Mountain

The painted mountain at the top of the hub's Overview.

- **The lane.** One picture is 880 x 480 px, twice the box in the hub. The painter is the trail map's (`PanoramaWork`, `PrintWork`), without names.
  It has its own request (`m_MNow`), its own view memory and its own two textures. The live view knows them as `SkiResortMountain0` and `1`.
- **One painter at a time.** A poster or the trail map stops a mountain that is not finished. The mountain starts again after it.
- **The foot of the picture.** `PanoramaState.Bottom` is the part of the height that the scan may fill (`PrintRules.MountainBottom`).
  0 is the share of the trail map, so every other picture keeps its pixels.
- **The view.** `PanoramaState.Sky` is the share of the height that stays sky over the ski area. An area with 110 m of relief or less
  (`PanoramaPasses.FlatReliefM`) gets `Flat`: a low view over the ground and a third of sky. Both are 0 for every other picture.
- **What lies on the ground.** `MountainGround` has a step from 0 (all snow) to 8 (none) and the leaves of the season.
  The hub samples the game's snow map on a grid of 14 x 14 points over the area. `MountainGroundRules.StepOf` finds the height that divides snow from
  bare ground best. A new step must explain 5 % of the points more than the last one. Before the first read of the snow map the date decides.
  The hub looks again every 1,200 frames. A new step, other leaves or another set of trails with snow paint a new picture.
- **Trails.** A trail with measured snow is white on bare ground. A trail without snow is a thin, pale line (`PrintScene.Trail.Dry`).
- **Collecting.** The hub adds trails, lifts and lodges to the request in slices of 0.4 ms (`SkiResortHubUISystem.Mountain.cs`).
  The line `Mountain picture [cost]` gives the longest frame. The limit is 1 ms.
- **Upload.** Four strips of 120 rows, one a frame. `IncrementUpdateCount` makes the live view read the texture again.
- **What the picture does not know.** The hour, the storm and a lift that stops are drawn by the hub over the picture (`Mountain.tsx`).
  Trees and roads are not part of the request's hash. So a picture older than five minutes is painted again when the hub opens.
