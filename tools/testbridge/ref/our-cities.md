# Our cities and the ski mod

Part of the test bridge's reference (quick start and the list of all sections: [README.md](../README.md)). Here: what holds only for Modular Ski Resort and
our test cities. Building in general: [building.md](building.md). How the game works: [playing.md](playing.md).

## The mod and the game's rules

- **Tourists:** a resort in a city whose attractiveness is already at 100 brings no more tourists, it only changes where they go. `tourism` reads all of it,
  and says so when Tourism Overhaul has replaced the tourist spawner.
- **Few guests in the evening** is the game's rule for the time left before sleep and work, not a missing path (playing.md, "Leisure and outings").
- **Parking:** `market` has `parkingFull` beside the general `parking`.
- **A guest's reasons:** `why citizen=` has `ski` with the open day, the ended ones, pass and budget ([ops-ski.md](ops-ski.md)).

## Building a ski area by script

Helpers: `power-helpers.js` (`__lvFeed(marker, pts, match)` powers a lift base station), `planner-helpers.js` (next section), and in `build-helpers.js` the
ones for the hub: `__hubB` (Buildings tab), `__track` (cat track, a stroke like `__trail`), `__placeYaw` (a tile picked in the hub).

- **Lift power.** A base station with its front at a powered road needs no line. Else start the low-voltage line on the base station's `SkiLiftMarkerLV` node, then leave it sideways (perpendicular to
  the lift bearing). Along the bearing the line fails with "Clearance too low" (lift cable). Backward, it fails with "Overlapping
  items" (station). Then run it to a road. High-voltage lines are refused at the marker.
  `__net('Low-voltage Line', [marker, sideways, beside the road, on the road])` does the same and says what refuses it. Check with
  `why building=<base station>`; the feed helper names the first station of that type, which can be the one of another hill.
- **A whole hill in ten calls:** road, `__place` base and top station, `__skiLift(base, top)`, two `__trail`, power, `lodge`, parking lot, `sign`.
- **From the hub's own buttons:** `engine.trigger('skiResort.launch', id)` with `sign`, `lodge`, `baseStation`, `topStation`, `lift`, `runGroomed`... (the item ids in
  SkiCatalog.cs). For a building: `__place(prefab, x, z, { yaw, start: () => engine.trigger('skiResort.launch', id) })`. The line: `launch lift`, click base,
  click top, Enter.
- `__trail([[x, z], ...], { item, create })` draws a trail from the top down and creates it. Start more than 15 m from an existing trail's corner points:
  a drag that begins on one of its handles changes that trail instead.
- **Stations face each other:** base yaw = bearing of the line + 180, top yaw = bearing. The tooltip of the second one says so when it is wrong.
- **Hub as checklist.** The hub problem rows (`__hub()`) name each missing piece: no power, no parking, unreached lodge.
- **Steep station: use a ground cable.** At the Lakeland gondola base on a steep shore, every overhead direction was refused.
  `__lvFeed(marker, pts, match, "Low-voltage Ground Cable")` from the marker to the road powered it.
- **Markers on slopes need a top-down camera** (tilt about 88). From an oblique angle the mouse ray hits the hillside before the marker.
- **Water on Lakeland.** The lake pump and the sewage outlet were refused at the west lake, and there is no groundwater west of the
  town. Groundwater pumps inside the town grid and an outlet on the north shore worked.
- **Winter soak.** `node tools/testbridge/soak.mjs <label> <out dir> --climate <prefab>` runs one month at 8x on the climate's coldest date and writes the snowmaking bill, open run-hours and census (`gb-soak.md` plus one JSON per run). The date override freezes one instant (the fraction of a month is the time of day): the default is 12:00, `--hour 3` runs the leg at night, and every run records a night probe per season. It changes the city's climate and money: never save, and load the save again before the next climate.
- **A clock jump and the trails.** Trails open only at the 07:00 morning check, after they held their depth for 6 hours. A jump past 07:00 finds them
  all closed: jump to about 04:00 and run on.
- **A forced slide needs an hour.** `hazard action=slide` starts nothing in the first game hour after a load.
- **loadcheck on a fresh save.** A save copied in the Saves folder under a new name was not listed, even after a restart (likely
  its asset id duplicates the original). Load the original with `__load(name)` and run `loadcheck.ps1 -NoLoad`. Send the bridge op
  `loadcheck begin` BEFORE the load, or part (a) scans the whole session and fails on vanilla "Duplicate prefab ID" lines.
- **Read the whole tooltip.** The refusal ("Overlapping items", "Clearance too low", "Slope too steep", "Not on shoreline") can sit
  in the middle of `__tips()`; `__lvFeed` prints it as an `ERR` line.

## The Resort Planner Build / fee / Undo (T327, `planner-helpers.js`)

T7 sheet steps 6-8 by data (WAVE5-MERGE finding 8). The helpers read the city's money (`money` op) and the planner's `skiResort.quickRuns`
binding, count `SkiTrail` entities before and after, and pause the sim while they measure (the speed comes back). Money must not be unlimited.

- `await __plScan("ft5-r4")`: opens the tool and scans a region (`ft5-r1`..`ft5-r4` or corners `"x,z x,z x,z"`). Needs Measurement
  diagnostics ON (the dev trigger refuses otherwise). Replies the state; `fee` is the preview total.
- `await __plBuild()`: Build. Replies `fee`, `charged`, `feeMatches` (charged equals the preview fee), `trailsMade`, `batchRuns`, `notice`.
- `await __plUndo()`: the hub's Undo. Replies `refund`, `expectedRefund`, `refundMatches`, `trailsGone`.
- `await __plProve("ft5-r4")`: all three; `ok` is true when the charge equals the fee, the refund equals the charge and the trail count is
  back. A region needs ground the planner accepts: scan a region of the loaded map (the ft5 regions belong to the field test 5 city).
- `await __plState()`: the binding's phase, fee, runs, tracks, buildDone / buildTotal, batchRuns, notice.

Felled trees do not come back on Undo (T7 report, call 4): not part of the proof. UNVERIFIED in game until a slot runs it.

## Replay a field map (r17)

A field slot that sees a wrong trail map (labels on labels, a disc under a name) dumps the live payload, and the browser harness replays it:

1. In game, open the hub's trail map (Plan or Panorama) on the area, then
   `{op: "trailMap", action: "dump", dir: "<repo>\\docs\\research\\field\\<date>", name: "slot12-plan-1080"}`. The reply names the file.
2. Copy the file into `mod/SkiResortUI/harness/dumps/` (git-ignored), serve the harness (`node mod/SkiResortUI/harness/serve.js`), and
   open `http://localhost:5173/harness/?mapDump=dumps/slot12-plan-1080.json`. The page loads the scenario "Trail map open, Ash Flat (runs,
   lifts, problems)" and sets `trailMap` to the file's payload: the game's labels, discs and key rows at the harness's text scale. The live
   relief and panorama images do not exist in the browser: the replay shows the Plan view on the cells (`relief` and `pano` cleared, `view` 0).
3. Pick the text scale in the harness and compare with the field shot. A layout rule fix is checked the same way (`npm run build` first).
