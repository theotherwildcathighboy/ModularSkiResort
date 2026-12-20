# TrailSystem.TrackEarth: the cat track grade's apply (engine door)

The trail tool's Cat track mode (EngineNotes/TrailStrokeToolSystem.Grade.md) queues ONE `Op.CatTracks` request on Create. The request
holds every pending piece in join order, with its grade path, its profile, its params and its previewed joins. `ApplyCatTracks` runs at
PostTool, as every other TrailSystem request.

## The door to the terrain

Gate TRAILTERRAIN (tools/check-trail-terrain.js) is a door table:

| Writer | The only Trail* file that may name it |
|---|---|
| `PipeBedWriter` | `TrailSystem.PipeEarth.cs` |
| `TrackBed` | `TrailSystem.TrackEarth.cs` |

No Trail* file names `HeightmapWriter`. A door file names its own writer only. The self-test plants a `TrackBed` outside its door and a
`HeightmapWriter` in the door.

## ApplyCatTracks

1. Each piece passes the trail rules (`TrailRules.Refusal`), and the city pays the fee of all pieces (`CanPay`). A refusal shows the
   trail notice and changes nothing.
2. `TrackBed.TryMap` finds the base map. Else NO_GRADING, and nothing changes.
3. The dry pass, in join order: `TrackBed.PlanOn` re-rasters each piece and runs every guard. The ground is the base map as it
   will be after the earlier pieces' writes (their after-images laid over the pre-image). Any refusal shows its reason, and nothing is written.
   This closes the old gap of "graded ground, no trail".
4. The writes, in join order. Each write is verified by readback. A failed write puts that piece's pre-image back and stops. The pieces
   written before it get their trails, and the tooltip says WRITE_FAILED.
5. One terrain epoch (`TrackBed.NoteChanged` -> `SkiRunCatalogSystem.NoteTerrainChanged`).
6. A trail per written piece: `Create` (fee, one undo step each), `FellTreesIn` (the one tree rule) and its joins.

Every path sets `LastCatTracks` (`CatTracksResult`: the request's sequence, the pieces built, the join index of the refused or
failed piece). The first line of the apply sets "nothing built", so an exception also reports. The tool keeps the pieces not built.

The ground stays graded after an undo or a delete. There is no terrain undo.

## Preview vs. Create

The tool previews each piece on today's ground. Create re-rasters each piece on the ground after the earlier writes. Where a branch
meets its trunk, the built grade can differ a little from the preview.

## Logs

One `Trail [track]` line per apply (GRADED, PARTLY GRADED) and per refusal, with each piece's plan line.
The GRADED line gives the phase times (dry pass, writes, trails). Each plan line gives its stage times (pre-image read, obstacles,
raster, guards, bands and after-image).

## The cost of a Create

The whole apply runs in one PostTool frame. A five-piece Create on Corwen (check of 2026-12-20, row b10) made a 200 ms frame:

- The dry pass took about 136 ms (pieces of 65, 24, 23, 10 and 14 ms). The pieces that cross runs cost the most: each one rates the
  crossed runs twice. The first piece also waits for the water sim (`GetSurfaceData` + `Complete`) and the first readback (9.1 ms).
- No rating is shared between pieces. A piece rates each crossed run once on its Before and once on its After. Inside its own rect
  both read the raster (the pre-image with the earlier pieces' after-images laid over it). Outside the rect they read the live CPU
  heights (`TerrainUtils.SampleHeight`), which do not hold the earlier pieces yet. So piece 2's Before is not piece 1's After, and the
  obstacle list (the run indices) is per rect. A cache across pieces would change the guard result.
- The five writes and their readbacks took about 6 ms. The five trails with their trees and joins took about 22 ms.

The four frames after it (52, 44, 41 and 36 ms) each log one `Catalog [rate]` bind of 0.2-0.6 ms, so the rater is not their cost.
Unverified: `HeightmapWriter` calls `TriggerAsyncChange` after each write. Our write does not set `m_LastWrite`, so
`OnHeightsChanged` asks for a readback of the whole cascade (`TerrainSystem.cs:3844-3853` in 1.7.0f1). The cascade re-render of the
next frame asks for its own readback of the changed rect (:4681-4695).
