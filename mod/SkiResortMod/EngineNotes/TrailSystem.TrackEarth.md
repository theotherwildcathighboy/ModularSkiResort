# TrailSystem.TrackEarth: the cat track grade's apply (engine door)

The trail tool's graded road (EngineNotes/TrailStrokeToolSystem.Grade.md) queues ONE `Op.CatTracks` request on Create. The request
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

1. Each piece passes the trail rules (`TrailRules.Refusal`) and the city limits (`CityLand.Refusal`), and the city pays the fee of all pieces (`CanPay`). A refusal shows the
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

The ground stays graded after the delete of a track. The undo of a create or of a Connect takes its ground back.
The step holds one `GroundPatch` per written piece (see the end of this page).

## JoinTrackEnds (Connect)

The hub's Connect on a cat track (`Op.JoinEnds`, `TrailSystem.JoinLooseEnds`) comes here with the track's loose ends.

1. Each end bends onto its host (`TrailEditRules.BendEnd`, at most 45 % of the track). The points past the bend stay bit for bit.
   `TrailEndRules.Seam` finds where the moved stretch starts.
2. `PlanTrackEnd` solves that stretch only: `GradeSolver.Run` on the live heights, then `TrackBed.PlanOn` on the base map. The params are the
   settings' (`TrackSettings`) at the track's own width, always following the ground. A track does not save that it was built with Dig
   only, so its new end is graded with cut and fill.
3. `GradeHold` keeps the rest. A raster ends in a round cap at both ends of its path. The cap at the seam would flatten the track's own bed, and
   the cap at the host the host's bed. So a texel nearer to the kept center line than to the stretch keeps its height, and so does every
   texel on another cat track. The other cat tracks also count as crossed runs in this solve, so the bench fades into their ground.
4. All ends are planned before the first write. An end that cannot be graded stays as it is, and the other one still joins. On a track so
   short that the two bends would meet, one end joins per click.
5. The writes, one terrain epoch, then the shape (`JoinShape`: free, m_Paid kept). One undo step holds the snapshot and a `GroundPatch`
   per write.

The undo (`TakeGroundBack`, `TrackBed.TakeBack`) puts a texel back only while it still holds the height the write gave it. Ground changed
since then stays. If the map refuses the write, the step stays on the stack and the track keeps its shape.

A refusal sets `JoinRefusal`, and the trail's row in the hub shows it (`joinRefused`). A normal trail's Connect sets it too.

The bed guard refuses any change of the ground outside the city. So Connect refuses an old cat track there, even when the bend adds no trail
area outside (`CityLand.Refusal` lets it go). This is on purpose. Connect grades the end again, and that writes terrain on land the city
does not own. The player buys the tile first.

A trail built beside a loose cat track end does not move it (`TrailJoinRules.JoinsAtBuild`). That would grade another track unasked. The
hub lists the end, and Connect joins it. Nothing runs on load.

## The Ground option of a built trail

`TrailSystem.Ground.cs` makes a groomed or natural trail a graded road and back (`Op.Ground`, the hub's `setTrailGround`).

1. To a road: the trail's own spine at one width. That is its mean width, held to 8 to 32 m, or 8 to 12 m for Dig only
   (`CatTrackModeRules.RoadWidth`).
   `WriteRoad` solves it (`SolvePlan`, the solve of Connect), runs the guards of `TrackBed.PlanOn` and writes. The trail itself is no obstacle of
   its own bed. A trail steeper than the limit (14 degrees) is refused with the missing length.
2. The charge is the fee of a cat track less what the trail has paid (`TrailRules.EditCharge`). It is taken after the write, so a refusal costs nothing.
3. The trail's glade trees and the trees on the new bed fall. The undo step has the snapshot with its snow, the trees and the ground.
4. Back to "As it is" writes the kind only (`SetFeatures`). The ground stays graded. Snow guns and lights stay only when their step is
   paid (`TrailRules.OffRoadBits`), because a road carries them free.

A refusal goes the way of Connect: `JoinRefusal` with `Ground`, shown in the trail's row.

## Preview vs. Create

The tool previews each piece on today's ground. Create re-rasters each piece on the ground after the earlier writes. Where a branch
meets its trunk, the built grade can differ a little from the preview.

## Logs

One `Trail [track]` line per apply (GRADED, PARTLY GRADED), per Connect (CONNECTED, PARTLY CONNECTED, NOT CONNECTED) and per refusal, with each piece's plan line.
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

## A regrade (`RegradeInputOf`, `WriteRegrade`)

The regrade of a built trail to an easier rating uses the same door, writer and undo patches (EngineNotes/TrailRegrade.md).
