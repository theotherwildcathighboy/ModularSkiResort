# TrailRegrade: a built trail brought to an easier rating

The bar of a picked trail has the chip "Regrade" with the symbol of an easier rating. It is there when the trail rates harder than "Keep to".
Without a "Keep to" it offers the next easier rating of any trail over green. The solve runs on a worker once per pick, so the chip is off when it
cannot be done, and its tooltip says why. A click shows the plan. The map shows every cell that moves (`Patches`), the bar the price, the earth and the deepest cut or fill.
Build writes it, Back drops it. Nothing changes the ground before Build. Back stands where Regrade was, so a double click pays nothing.

A solve that fails is logged once and refuses. The trail tool stays on. While a terrain change waits for its epoch there is no offer, because the
CPU heights are still the old ones (`TerrainEpochPending`).

| File | What it does |
|---|---|
| `TrailRegradeRules.cs` | pure: the new line of the middle, the new ground, the refusals, the rating of the result |
| `TrackBed.cs` (`TryRegrade`, `PlanOf`) | reads the ground and what must stay, puts the solved change on the base map |
| `TrailSystem.TrackEarth.cs` (`RegradeInputOf`, `WriteRegrade`) | the door to the terrain (gate TRAILTERRAIN): no second writer |
| `TrailSystem.Regrade.cs` | which trail may have it, the price, the undo step |
| `TrailStrokeToolSystem.Regrade.cs` | the offer, the worker, the preview, the dock's clicks |

## The line

`RatingBandRules` reads two values. S is the steepest stretch that drops 30 m, P is the steepest 30 m (`RatingBandRules.PitchM`).
The live estimate and the finished rating read the same window, so the solve does too.

1. Each window at 97 % of a limit or over it gives its steps a cap of 92 % of that limit. All other steps may be as steep as the ground is.
   So a short steep roll that the rating accepts stays.
2. The new line is the middle between the lowest line over the ground and the highest line under it, both within the steps. No other line
   within the steps has a smaller deepest cut or fill.
3. Its corners are rounded and the windows are read again, until none is over.

Both ends keep their height, so a joined trail, a cat track or a lift station at an end needs nothing. The game reads the height at a point from the
cells round it. So no cell within a cell's diagonal of an end moves. The line itself stays for these meters too. If it then finds no answer, it may move
there and only the cells stay. From there on a cell moves at most 0.3 m per meter of distance (`EndRise`). So a trail that starts at 50 % gets no hump
at the trail or the station it joins.

A mean slope close under the limit leaves no room for 92 %, or the work is deeper than 12 m. Then the solve aims at 96.5 %. A mean at the limit or over it is EndToEnd. One from 90 % of it
on without an answer is TooClose.

The rating of a trail is the smaller of two measures: its easiest line and its center line. So the center line in the band is enough, also where the
easiest line reads harder. The live estimate reads the center line alone, so both must be in the band. The finished ground is rated the way the game does it, in the heightmap's own steps. If it misses the
rating, the solve tries twice more with a gentler aim, then refuses.

## The ground

The whole cross-section moves up or down with the middle. The side slope stays. A cat track is cut level across instead. On a 40 m wide trail
over a 40 % side slope, a level cut is 8 m deep at each edge. Every meter of the trail would need it. The rating does not.

A trail wider than 60 m moves only 30 m to both sides of its middle (`MaxHalfM`). The rest of it keeps its ground. The rating reads the middle, and on an
open face of 300 m the whole width would be 600,000 m3 of earth.

Beside the middle the rolls are evened out along the trail, so a groomed trail has no waves at its edges. Beyond the edges a change runs
out by 1 m per 2 m, on top of the ground's own slope. Between two legs of a zigzag the ground takes a share of both.
No bank gets more than 0.7 m per m steeper by the work, also inside a bend (`RunOut`). One cell between two legs can get 1.2.

What stays:

- Lots. A change may grow by 1 m per 2 m of distance from them. So no wall stands at a building.
- Cat tracks, roads, railways and paths at grade, snow sheds and a T-bar's track, with the same run-out.
- Trails with park features. A halfpipe is shaped ground.
- Another trail or a bowl whose rating would change, or whose rating did not finish. The solve rates the ones it touched, before and after. It holds these and runs again.
  A bowl is rated by its outline alone, as everywhere.
  A trail that keeps its rating may move with the ground. Without this rule a trail that crosses another one could not be regraded.
- Lift towers, ropes, water and land outside the city: `GradeGuards.Check`, the cat track's own guards.

## Refusals

| Reason in the log | In the chip's tooltip (hubText.ts `REGRADE_WHY`) |
|---|---|
| EndToEnd: one even slope from end to end is over the limit | ENDS |
| TooClose: that slope is so close under the limit that no line keeps the rating | CLOSE |
| TooDeep: more than 12 m of cut or fill | DEEP, with the depth it would need |
| Lot, Run | BUILDING, WAY |
| Guard: water, land, lift line or tower | WATER, LAND, LIFT |
| TooLarge, StillHard, a height that is no number, no heightmap, a failed solve | GROUND |

Bowls, cat tracks and old run areas get no offer. A trail that still shows the rating of an old run is offered by the rating of its ground. The
regrade takes the old rating away, and the undo brings it back. A trail with a terrain park or park features
gets none either: its features stand on the ground they were built for.

## Build

The write is the ground the player saw. Something may have been built there while the plan was open. So `PlanOf` reads the lots, the ways, the lifts and the
water again and refuses when a changed cell is too near (`StillFree`, `GradeGuards.Check`). No notice says so: the plan closes and the offer is solved
again with what stands there now. It avoids the new thing, or the chip is off and its tooltip gives the reason. `PlanOf` reads the base map and moves each cell by what the solve moved it. The solve read the
heights with the ground that roads and lots lay over the map, so the change is carried over, not the height. If more than a quarter of the changed
cells are not at the height that was solved, nothing is written.

The price is the earth's, 1 per m3 (`PipeEarthworks.Cost`, the halfpipe's price). A cat track pays by its area and has no earth price. The
price is not part of the trail's paid sum: the ground stays when the trail is deleted, so it is not refunded. Delete says the sum that comes back.

One undo step takes the ground and the money back. The rating follows the ground (the terrain epoch), so no rating is saved. The trail keeps its line,
width, kind and snow. No tree is felled, so the undo has none to stand up.

What stands there follows the ground by itself. The game moves trees, trail masts and snow guns (`GroundHeightSystem`). The ribbon follows by its terrain
signature, the signs by their height check (`Drifted`).

## Measured

Five test cities have 89 trails harder than green. On their real heights 49 of them reach the next easier rating:

- 28 of 35 black trails reach blue.
- 12 of 13 double black trails reach black.
- 9 of 41 blue trails reach green.

The others are too steep from end to end, too close to the limit, or need more than 12 m. None gets two ratings easier. All 49 rate as promised on
the finished ground. Without the gentle start at the ends it would be 51. The earth is 3,000 to 220,000 m3. A solve takes 1 to 30 ms on the worker.

Tests: tests/TrailBatch, `TB-RG`. `TB_ONLY=RG` runs these alone and prints a table.
