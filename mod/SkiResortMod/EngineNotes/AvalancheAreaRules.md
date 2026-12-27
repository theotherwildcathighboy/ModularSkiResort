# AvalancheAreaRules: what the avalanche view draws

A mountain map has thousands of paths, and most of them reach nothing. A drawing of all paths covers the map and says nothing. So the view
shows only the paths that can harm a building, a road or a track. It draws them as areas, like a hazard map.

## The size that arrives

The largest size of a path is the wrong number for a building. On Old Tappan 43 paths reach a building, and 33
of them can carry size 4 or 5 somewhere. But most of these buildings stand at the top or at the very end. `SizeAt` gives the size at a place on the path:

- It grows with the slope above. After some meters it is the size that this part of the slope alone could carry (`MaxSize`).
- It dies out toward the end. With only as many meters to go as a smaller size runs, it is that smaller size.

The largest path is 830 m long, so a size 5 slide arrives nowhere as a size 5. The class "Large or historic" is size 4 then.
A building counts with the size at the point where the path comes closest to it.

Where only size 1 arrives, a building does not count, because such a slide hurts nothing (`AvalancheSizeRules.Harms`). This also leaves out
the start of a path. Within 90 m of the release a slide is size 1 at most. So a turbine or a top station on the ridge above a slide is not
in danger, and no other rule is needed for it. A drawn path still shows its size 1 parts in yellow.

| Recorded city | Paths | Reached at all | Exposed (size 2 or more) | Size 2 | Size 3 | Size 4 |
|---|---|---|---|---|---|---|
| Corwen | 894 | 6 | 0 | 0 | 0 | 0 |
| Old Tappan | 3,726 | 43 | 15 | 6 | 3 | 6 |

The counts are from a corridor with the size's margin added. The corridor is now the half width alone, so they can only be lower.

All 15 paths can carry size 5 somewhere. The highest of the buildings stands 42 m under its release and 89 m along the path.
The height of a building over the path is not read. On Old Tappan some turbines stand 20 to 37 m above the gully beside them.

## The areas

1. `Paint` puts each exposed path into a raster of 14 m cells. A cell gets the class that the slide has there, and the highest class wins.
2. `Close` fills gaps of up to 56 m between neighbors. So a slope with many paths is one area.
3. `Shape` blurs the raster over 3 x 3 cells and cuts it at the half classes. The result is strips 7 m wide with smooth ends, and one edge
   around the whole area. No two strips cover the same ground, so the see-through colors do not add up.

Each line knows the heights under it, and the renderer's box is only that high. This is needed. `OverlayRenderSystem` gives a projected line a box as high
as the whole terrain. 3,358 such lines cost about 13 ms a frame (EngineNotes/SkiSlopeOverlaySystem.md). A strip is cut where its ground
rises more than 40 m.

Old Tappan needs 3,451 strips and 1,178 edge pieces, Corwen none.

Paths that reach nothing are not drawn at all. A tint for them would cover most of a mountain map again.

Tests: TrailBatch AV-A1 to AV-A5.
