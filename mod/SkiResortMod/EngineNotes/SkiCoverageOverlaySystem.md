# SkiCoverageOverlaySystem: the coverage colors on the trails

While a grooming shed or a pump house is placed or selected, each trail of its ski area gets a band:

| Color | Meaning (`CoverageLook`) |
|---|---|
| green | covered already |
| bright blue | covered by the first groomer or pump of this building (selected: by its next one) |
| light blue | covered only with all four |
| gray, narrower | not covered |

An avalanche cannon colors the trails that have a start zone. Bright blue: this cannon reaches it. Green: another one does, so the cannon in
the hand gains nothing there. Gray: none does. A ring shows the reach. The numbers come from `SkiHazardSystem.CannonLooks` and are new with
each frame, without a search. The line at the cursor (`SkiParkingRingTooltipSystem`) reads `Ghost`.

## What it takes from vanilla (decompile 1.7.0f1)

- `CoveragePreviewSystem.OnUpdate` (:316) returns at once when no service building was updated and the service is the same. So a ghost
  that rests costs nothing. Here the ghost counts in steps of 8 m (`SkiOperationsSystem.Coverage`).
- Vanilla puts its searches into the pathfind queue, and the roads keep their last colors until the result is there. Here a search runs in
  steps, 0.3 ms a frame at most, and the last colors stay.
- A search that runs is finished before the next one starts. A fast ghost would else never get colors.
- `NetColorSystem` (:171-191) writes two values per road edge, and the shader blends them. A trail is covered or not covered as a whole, so
  one color per trail is enough.

## Drawing

The bands are projected lines. The draw job of the trail tool (`TrailOverlayBurst`) replays them, so there is no new job and no new layout
guard row. The calls are built again when the colors, a trail or the zoom changed. All edges of a color come before its bands, so a join of
two trails has no line through it.

The colors are in `CoverageColors`. Each step is at least 15 apart in CIE lightness, so they stay apart without color vision. Dark bands
have a white edge and light bands a dark one. The test TB-CC checks both against snow and summer grass.

The overlay shows only with the object tool and the default tool. So it never lies on the lines of the trail tool. It shows nothing while a
standing building is moved: the plan still counts the old place.

## Cost

60 trails and 3 sheds, in the host: one search 1.75 ms before, now 26 steps of 0.13 ms at most.
