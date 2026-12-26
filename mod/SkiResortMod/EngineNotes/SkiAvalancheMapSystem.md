# SkiAvalancheMapSystem: the scan of the map and its view

Engine citations are `Game.X/File.cs:line` in the decompile 1.7.0f1.

## Why the heights are copied first

`TerrainSystem.OnUpdate` completes all its height readers every frame (Game.Simulation/TerrainSystem.cs:3862-3868). A job that reads the
heights for 100 ms would hold up the next frame for 100 ms. So only the copy reads them. It takes 64 of the 1024 rows each frame, and it is
done after 16 frames. The water depth of each cell comes in the same job.

All later jobs read the copy. They are short too: 128 paths, 256 corridors or one pass over the raster a job. The main thread can pick up a waiting job while it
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

- Buildings: the static object tree, only branches with `BoundsMask.HasLot`. The footprint must touch the corridor (the half width of the
  largest slide there, the most its snow can cover). Ruins that belong to the map count too, because the game gives them the same component.
- Roads, train and tram tracks: the net tree, 9 points on each edge. A narrow track can pass between two points. The job then looks along
  the edge for the crossing, with the slide's own search (`HazardWorldRules.Crossing`). An edge with the composition flag Tunnel does not count.
  A raised edge (pillars or walls) counts where the slide reaches it, by the rule of a trail's slide (`HazardWorldRules.ClearanceM`). The
  ground under it comes from the scan's 14 m grid. The slide reads the exact terrain, so a deck near the limit can differ.
- A road under a snow shed still counts. The shed saves the road, and the path is still there.

## Ski areas are left out

A path that touches a trail, a lift line or a building of a ski area belongs to that area (`AvalancheZone.Own`). Trails and lift lines
count from farther away: the size's margin is added to the corridor (`ApartM`). The view does not
show it and no map slide runs there. The slides of the resort own that ground, so no slope has two systems. The resort's ground comes
through `IMapSlideHost.OwnGround`.

## Questions from the slides

`AskReach` runs the same job for a few given slides and lists what stands in their way (`SkiAvalancheMapSystem.Reach.cs`). Such a slide
brings the rows of its own snow (`SlideWidthRules.Rows`). So it hits only what its snow covers, and that lies inside what the view shows. A second job lists which of those buildings have people inside.

## The view

The paths show in the game's Disaster Control info view (prefab name `DisasterControl`, the name in the game's own UI). The hub has no
hazard view, and a new one would need a new binding. The name of the open view is read only when the view changes.

One Burst job a frame draws the lines. They are ready since the scan (`AvalancheAreaRules`). The colors are in `AvalancheZoneColors`: three
steps of brightness, at least 15 apart in CIE lightness on snow, on grass and on gray.

## The legend

The game's panel for the view lists only the game's own infomodes. An entry of ours in that list needs an infomode prefab. An entry in the
panel itself needs `moduleRegistry.extend` on an internal path, and the bundle gate bans that. So the hub draws a card beside the panel
(`AvalancheLegend.tsx`, binding `avalancheLegend`), like the Ski Bus card beside the info panel.

- The card stands to the right of the panel, with its top edge at the panel's. The panel's height changes with the text scale and with its
  fold button. At text scale 1.5 there is no room under it. Its width is a formula in index.css, so the place beside it is always free.
- When the player picks the view from the game's info view menu, the menu stays open and the panel stands beside the menu. The card then
  moves right by the width of the menu. The width follows from the longest row of the game's own list (`infoviews$`).
- The game hides its panel for a selected object, for a panel in the middle of the screen and in photo mode. The card hides too.
- The colors come from `AvalancheZoneColors` through the binding. The UI has no copy of them.
- "Still being computed" shows only until the first result. A later scan keeps the old areas on screen.

## Memory

During a scan: 9 MB (heights 4 MB, flags 1 MB, order 4 MB). The raster (1 MB) takes the place of the order later. Kept: about 5 MB, 4 of them the heights that a slide is walked on. With the option off nothing is allocated, and a result that
is there goes at once.
