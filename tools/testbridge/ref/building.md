# Building a city

Part of the test bridge's reference (quick start and the list of all sections: [README.md](../README.md)). Here: test cities, the Resort Planner helpers, replaying a trail map.

## Building a test city

Setup does not need to be pretty. Use `unlock`, `money` with `unlimited`, and `demand`. Then build roads with `tool` and real clicks, and zones with
`tool` and a real drag. `prefabs` finds the exact names. `status.bridgeBuild` shows when the deployed bridge was built.

Example: fly to a spot, click it, wait for an entity to appear, read it back.

```js
engine.call("skitest.cmd", JSON.stringify({ op: "seq", steps: [
  { op: "camera", wx: 120, wz: -340, zoom: 300, tilt: 50 },
  { op: "settle" },
  { op: "move", wx: 120, wz: -340 },
  { op: "hover" },
  { op: "click" },
  { op: "waitFor", all: ["Game.Objects.Transform", "SkiResortMod.Systems.SomeComponent"], timeout: 600 },
  { op: "dump", all: ["SkiResortMod.Systems.SomeComponent"], show: ["Game.Objects.Transform"] },
  { op: "key", keys: "alt+f1" }
] }))
```

Then poll `seqStatus` until `done`.

## Placing

`__place` and `__net` (`build-helpers.js`) look straight down on the job, ask the game before every click and say why when it refuses.

```powershell
node tools\testbridge\br.mjs js "__place('TramDepot01', 1200, -340, {tries: 9, turn: true})" --with build-helpers.js
node tools\testbridge\br.mjs js "__net('Medium Road', [[0,0],[120,0],[120,90]])" --with build-helpers.js
```

- `__place(prefab, x, z, {yaw, tries, step, turn})` returns `{ok, prefab, entity, x, z, yaw, tried}` or `{ok: false, refused}` with the tooltip's words
  ("Overlapping items", "Road required"). `tries` spots in rings of `step` meters, `turn` = four rotations per spot, `yaw` = degrees. `ok` means
  that a new object of the prefab stands in the city, not that a click was sent.
- `__net(prefab, points, mode)`: a point is `[x, z]` or `[x, z, height above the ground]`. `built` counts the new pieces, `stoppedAt` is the point
  the game refused. The pieces before it stay.
- A job that takes more than a few seconds: `--timeout` (60 s by default). Points farther apart than one view: split them.
- `br.mjs prefabs match=Depot` finds the exact names. What the game allows is `canApply` of `hover`. A tile picked in the hub has other helpers: `__placeYaw`, `__hubB`.

## A transit line

```powershell
node tools\testbridge\br.mjs line action=create type=Bus "stops=[[1200,-340],[2400,900],[1900,1500]]" vehicles=8
node tools\testbridge\br.mjs line action=delete line="Bus 3" stops=true
```

- The stops in the order of the round; the line closes at the first one by itself. A stop is `[x,z]`, or as text `stops="1200,-340;346188:3;SkiLodgeGrand"`:
  a point, the id of a stop or a building, a prefab name. A building stands for the street beside it.
- A stop of the type within `reach` (40 m) is used again, else a new one is placed by the nearest road, on the side where the point lies. Vehicles
  drive on one side, so the way back needs its own stops across the street. `reach=0` always places new ones.
- It uses the route tool with real clicks (`__line` in `build-helpers.js`): the game must be in front, the simulation may be paused. Before a click it
  checks that the tool holds the right stop, that the path search is over and that the game allows it.
- The reply: `ok`, `line`, `entity`, `stops` (`new` or not), `target`, `max`, `warnings`, `text` from `transit`. Refused: `refused`, `stoppedAt` (index of the
  stop) and `placed`, the new stops that stay without a line.
- Subway stations have one stop per direction: `dump all=["Game.Routes.TransportStop","Game.Routes.SubwayStop"]` lists them. Give the ids in the order of the
  round, out on the right-hand track, back on the other. The helper looks at a platform from the side in the underground view, since the entrance hides it from above.
- No vehicle comes though the depot has some: every failed request doubles the wait for the next one, up to about a minute at speed 8. Look first at the
  depot's `m_RoadEdge` (0:0 = no road at the middle of its front), then at the track (next section).
- The line starts empty: vehicles come from the depots while the simulation runs. Look at `transit` before you add one, all lines of a type share them.

## A subway

- `SubwayStation01`: 24 x 16 m by a road, platform 200 m long, 20 m deep, along the building's own x axis. A building in the way has to go first (`__doze`).
- `SubwayYard01`: 352 x 160 m, road along the middle of its front. Its tracks are four separate groups. Seen from the front, the ends lie 30 m behind the
  middle and closer. The trains stand on the three groups in front; the double track at the back holds none. Connect a group with trains.
- Track: `__net('Double Subway Track', [[x,z,-20],[x,z,-32.5]])`. The third value is the depth below the ground at that point, 50 m at most; the slope limit is 20 %.
  First `engine.trigger('tool.setElevationStep', 2.5)`. Curves: `'SimpleCurve'` with start, corner, end; the corner has to keep to the slope limit too.
- "Overlapping items" below the ground is a tunnel: `dump` the edges and look at their height. Leave more than 10 m between a subway and a road tunnel.
- `heights` reads the city that is loaded now. Check with `now` which one that is.

## Building a city from scratch (citybuilder, 2026-11-15)

Helper files, loaded into the game UI with `node tools/testbridge/cdp-eval.mjs --page gameui --file <file>` after
`helpers.js` (or `bridge-call.mjs --inject <file> --force`; `load-save.ps1` re-injects them after a load, see "Helpers after a load"):

- `cdp-eval.mjs` evaluates JS in one Gameface CDP page chosen by URL substring. The gameface MCP only reaches the game UI
  (`gameui`). The in-game Paradox Mods screen is a second page (`modsui`), and playsets are switched there by MouseEvent dispatch
  (Gameface has no `PointerEvent`). Adding a mod to the active playset freezes the game for up to ~2 minutes while it loads.
- `pm-helpers.js` drives Placemaker (`__pmBuild(recipe, preset, outline)`): about 10 s per zoned grid, the fastest way to a town.
- `build-helpers.js`: `__net` (draw a net), `__place` (place an object; both above, "Placing"), `__doze` (bulldoze with the tooltip Yes), `__hubB` (hub
  Buildings tab), `__track` (cat track), `__count`.
- `power-helpers.js`: `__lvFeed(marker, pts, match)` powers a lift base station.
- `planner-helpers.js`: `__plScan`, `__plBuild`, `__plUndo`, `__plProve` (the Resort Planner's Build / fee / Undo by data, see its section).

What worked and what did not:

- **Lift power.** Start the low-voltage line on the base station's `SkiLiftMarkerLV` node, then leave it sideways (perpendicular to
  the lift bearing). Along the bearing the line fails with "Clearance too low" (lift cable). Backward, it fails with "Overlapping
  items" (station). Then run it to a road. High-voltage lines are refused at the marker.
- **Check tooltips before every click.** A refused click leaves no trace. Read `__tips()` while hovering: it shows "Place" or the
  refusal ("In water", "Overlapping items", "No Road Access").
- **Esc can open the pause menu.** That pauses the sim silently. `__find('Resume Game')` returns `[]` when not paused, and an
  empty array is truthy, so test `.length`.
- **Water buildings.** The river pump refused every off-road placement. A groundwater pump on a short stub road worked first try.
- **Hub as checklist.** The hub problem rows (`__hub()`) name each missing piece: no power, no parking, unreached lodge.
- **Steep station: use a ground cable.** At the Lakeland gondola base on a steep shore, every overhead direction was refused.
  `__lvFeed(marker, pts, match, "Low-voltage Ground Cable")` from the marker to the road powered it.
- **Markers on slopes need a top-down camera** (tilt about 88). From an oblique angle the mouse ray hits the hillside before the marker.
- **Read the whole tooltip.** The refusal ("Overlapping items", "Clearance too low", "Slope too steep", "Not on shoreline") can sit
  in the middle of `__tips()`; `__lvFeed` prints it as an `ERR` line.
- **Water on Lakeland.** The lake pump and the sewage outlet were refused at the west lake, and there is no groundwater west of the
  town. Groundwater pumps inside the town grid and an outlet on the north shore worked.
- **Winter soak.** `node tools/testbridge/soak.mjs <label> <out dir> --climate <prefab>` runs one month at 8x on the climate's coldest date and writes the snowmaking bill, open run-hours and census (`gb-soak.md` plus one JSON per run). The date override freezes one instant (the fraction of a month is the time of day): the default is 12:00, `--hour 3` runs the leg at night, and every run records a night probe per season. It changes the city's climate and money: never save, and load the save again before the next climate.
- **Soaks bring the game to the front.** An unfocused game runs 8x at about a quarter of the speed. `soak.mjs` and the `soak` step of
  `sheet.mjs` run `focus-game.ps1` first (`focus-game.mjs`) and print its line. When the focus fails, the run goes on, only slower.
- **Skipping months.** The bridge op `time` with `minutes` moves the clock: 1440 minutes is one month (one in-game day is one month).
  At 8x a month takes about 9 minutes. The date bar shows short month names ("Dec 2026"): a wait loop that looks for "December"
  never ends.
- **A clock jump moves the clock only.** Snowcats, riders and cars stay where they are. Trails open only at the 07:00 morning check, after
  they held their depth for 6 hours. A jump past 07:00 finds them all closed: jump to about 04:00 and run on.
- **A forced slide needs an hour.** `hazard action=slide` starts nothing in the first game hour after a load.
- **A signature-building popup pauses the sim.** Call `popups` and set the speed again in every wait loop.
- **Placing by script needs the game window in front.** Run `focus-game.ps1` first. The sim may be paused.
- **Photo Mode camera.** The bridge `pm` op with `cam` took effect only right after Photo Mode was switched on, with the game focused
  and about 8 s to settle. Later `cam` moves in the same session were ignored, even after off and on; `photo` then wrote identical
  frames. Check each frame before taking the next.
- **loadcheck on a fresh save.** A save copied in the Saves folder under a new name was not listed, even after a restart (likely
  its asset id duplicates the original). Load the original with `__load(name)` and run `loadcheck.ps1 -NoLoad`. Send the bridge op
  `loadcheck begin` BEFORE the load, or part (a) scans the whole session and fails on vanilla "Duplicate prefab ID" lines.
- **Switching the playset in game closes the game** within a minute or two, with no crash dump and no shutdown lines in the log.
  Not always: on 2026-12-02 (1.7.0f1) the SDK switch froze the game for about 2 minutes, loaded the new mod set live and kept
  running. Treat that run as tainted (code mods load once per run) and restart; `start-game.ps1 -Playset` does this for you.
  Plan for a restart after each playset switch.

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
