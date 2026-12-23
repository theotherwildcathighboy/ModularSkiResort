# AvalancheAreaRules: what the avalanche view draws

A mountain map has thousands of paths, and most of them reach nothing. A drawing of all paths covers the map and says nothing. So the view
shows only the paths that reach a building, a road or a track, and it draws them as areas like a hazard map.

## The size that arrives

The largest size of a path is the wrong number for a building. On Old Tappan 33 of the 43 paths that reach a building can carry size 4 or 5
somewhere, but most of these buildings stand at the top or at the very end. `SizeAt` gives the size at a place on the path:

- It grows with the slope above. After some meters it is the size that this part of the slope alone could carry (`MaxSize`).
- It dies out toward the end. With only as many meters to go as a smaller size runs, it is that smaller size.

The largest path is 830 m long, so a size 5 slide arrives nowhere as a size 5. The class "very large" is size 4 then.
A building counts with the size at the point where the path comes closest to it.

| Recorded city | Paths | Exposed | Small (1, 2) | Large (3) | Very large (4, 5) |
|---|---|---|---|---|---|
| Corwen, by the arriving size | 894 | 6 | 6 | 0 | 0 |
| Corwen, by the largest size of the path | 894 | 6 | 0 | 1 | 5 |
| Old Tappan, by the arriving size | 3,726 | 43 | 34 | 3 | 6 |
| Old Tappan, by the largest size of the path | 3,726 | 43 | 5 | 5 | 33 |

## The areas

1. `Paint` puts each exposed path into a raster of 14 m cells. A cell gets the class that the slide has there, and the highest class wins.
2. `Close` fills gaps of up to 56 m between neighbors. So a slope with many paths is one area.
3. `Shape` blurs the raster over 3 x 3 cells and cuts it at the half classes. The result is strips 7 m wide with smooth ends, and one edge
   around the whole area. No two strips cover the same ground, so the see-through colors do not add up.

Each line knows the heights under it, and the renderer's box is only that high. This is needed: `OverlayRenderSystem` gives a projected line a box as high
as the whole terrain, and 3,358 such lines cost about 13 ms a frame (EngineNotes/SkiSlopeOverlaySystem.md). A strip is cut where its ground
rises more than 40 m.

Old Tappan needs 8,871 strips and 3,014 edge pieces, Corwen 1,180 and 632.

Paths that reach nothing are not drawn at all. A tint for them would cover most of a mountain map again.

Tests: TrailBatch AV-A1 to AV-A4.
