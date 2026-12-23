# SkiAvalancheMapSystem: the scan of the map and its view

Engine citations are `Game.X/File.cs:line` in the decompile 1.7.0f1.

## Why the heights are copied first

`TerrainSystem.OnUpdate` completes all its height readers every frame (Game.Simulation/TerrainSystem.cs:3862-3868). A job that reads the
heights for 100 ms would hold up the next frame for 100 ms. So only the copy reads them. It takes 64 of the 1024 rows each frame, and it is
done after 16 frames. The water depth of each cell comes in the same job.

All later jobs read the copy. They are short too: 128 paths or 256 corridors a job. The main thread can pick up a waiting job while it
waits for another one, and a long job would then be a hitch.

## When it scans

| When | Why |
|---|---|
| after a load, or when the option goes on | there is no result yet |
| once a game day | the terrain or the city changed |
| when the view opens, and every 15 s while it is open | the player builds or shapes the terrain and wants to see the effect |

No event tells that the terrain changed. A full scan is cheap, so there is no test for a change. The old result stays on screen until the
new one is ready.

## What stands in a path

- Buildings: the static object tree, only branches with `BoundsMask.HasLot`. The footprint must touch the corridor (the slide's half width
  and the size's margin).
- Roads, train and tram tracks: the net tree, 9 points on each edge. An edge with the composition flag Tunnel or Elevated does not count.
  A trail's slide uses the measured height over the ground for that (`HazardWorldRules.Bridged`). The flag is enough for a map view.
- A road under a snow shed still counts. The shed saves the road, and the path is still there.

## The view

The paths show in the game's Disaster Control info view (prefab name `DisasterControl`, the name in the game's own UI). The hub has no
hazard view, and a new one would need a new binding. The name of the open view is read only when the view changes.

One Burst job a frame draws the bands. Old Tappan needs 39,800 lines, the slope overlay's limit is 40,000. The colors are in
`AvalancheZoneColors`: four steps of brightness, at least 15 apart in CIE lightness, and the width is the slide's width.

## Memory

During a scan: 9 MB (heights 4 MB, flags 1 MB, order 4 MB). Kept: under 1 MB. With the option off nothing is allocated, and a result that
is there goes at once.
