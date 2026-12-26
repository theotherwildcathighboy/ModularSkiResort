# PanoramaSystem.Mountain

The painted mountain at the top of the hub's Overview.

- **The lane.** One picture is 880 x 480 px, twice the box in the hub. The painter is the trail map's (`PanoramaWork`, `PrintWork`), without names.
  It has its own request (`m_MNow`), its own view memory and its own two textures. The live view knows them as `SkiResortMountain0` and `1`.
- **One painter at a time.** A poster or the trail map stops a mountain that is not finished. The mountain starts again after it.
- **The foot of the picture.** `PanoramaState.Bottom` is the part of the height that the scan may fill (`PrintRules.MountainBottom`).
  0 is the share of the trail map, so every other picture keeps its pixels.
- **Collecting.** The hub adds trails, lifts and lodges to the request in slices of 0.4 ms (`SkiResortHubUISystem.Mountain.cs`).
  The line `Mountain picture [cost]` gives the longest frame. The limit is 1 ms.
- **Upload.** Four strips of 120 rows, one a frame. `IncrementUpdateCount` makes the live view read the texture again.
- **What the picture does not know.** The hour, the storm and a lift that stops are drawn by the hub over the picture (`Mountain.tsx`).
  Trees and roads are not part of the request's hash. So a picture older than five minutes is painted again when the hub opens.
