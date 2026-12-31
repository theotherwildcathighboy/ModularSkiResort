# Building a city

Part of the test bridge's reference (quick start and the list of all sections: [README.md](../README.md)). Here: how to build in the game by script. How the game works: [playing.md](playing.md). Our own cities: [our-cities.md](our-cities.md).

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
  { op: "waitFor", all: ["Game.Objects.Transform", "MyMod.Systems.SomeComponent"], timeout: 600 },
  { op: "dump", all: ["MyMod.Systems.SomeComponent"], show: ["Game.Objects.Transform"] },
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
- `__replace(prefab, a, b)` changes a standing street (Small Road to Small Road Oneway) by a drag along it. The drag from a to b is the direction of a one-way
  street. Two clicks keep the old direction of each piece: a bus line then has no way through and `city` says Pathfind Failed.
- `__lights([[x, z], ..], on = false)` takes the traffic lights off crossings. The game puts them by itself where a medium or large road meets another:
  `dump all=["Game.Net.TrafficLights","Game.Net.Node"]` lists them.
- `__zone(prefab, a, b)` zones the rectangle between two corners with the marquee, replaces an older zone and returns `cells`. Low density in Europe is
  `EU Residential Low`; streets 112 m apart leave two rows of full lots (6 cells of 8 m each).
- `__tiles([[x, z], ...], buy)` opens the map tile view, clicks each tile and returns `price` and `upkeepPerMonth`; `buy` = true pays. The upkeep is the
  larger number: a tile costs about 1.1 times its price again EVERY month (one tile of a mountain slope: 30,400, then 33,800 a month).
- `__budget(name, percent)` sets a service's budget by its name in the economy panel; without arguments it lists what each service costs. `__tax(area, rate)`.
- `__place(..., { start: () => engine.trigger(...) })`: a mod's own button arms the tool instead of the bridge.
- `warned` of `__place`: the game builds in spite of a warning. An outlet 50 m from the shore only says "Not on shoreline": `strict: true` takes that as a refusal.
- A building away from the street needs its pipe: `__net('Combined Small Pipe', [street, marker])`; the marker is the net node by its front.
- A job that takes more than a few seconds: `--timeout` (60 s by default). Points farther apart than one view: split them.
- `br.mjs prefabs match=Depot` finds the exact names. What the game allows is `canApply` of `hover`.

## Where to build, and what is in the way

```powershell
node tools\testbridge\br.mjs sites near=1200,-340,800 prefab=TramDepot01 --pick text
node tools\testbridge\br.mjs net "points=[[0,0,-20],[600,0,-32]]" "prefab=Double Subway Track" --pick text
node tools\testbridge\br.mjs doze at=1200,-340 dry=true --pick text
```

- `sites` gives `x`, `z` and `yaw` for `__place`: the lot stands beside the road with its front to it. A spot with something in the way names it, so
  `doze id=...` can clear it.
- `net` reads before you draw: each tunnel, street and pipe on the way with its height above or below the planned line. `bodyFromLineM` is the room it takes.
- `doze` works without the window in front and below the ground. `__doze(x, z)` in `build-helpers.js` is the player's way: the tool, a click, the question.
  It needs the spot in the picture: move the `camera` there first. "no confirm" only means that the game asked nothing; look with `doze dry=true`.

## A transit line

```powershell
node tools\testbridge\br.mjs line action=create type=Bus "stops=[[1200,-340],[2400,900],[1900,1500]]" vehicles=8
node tools\testbridge\br.mjs line action=delete line="Bus 3" stops=true
```

- The stops in the order of the round; the line closes at the first one by itself. A stop is `[x,z]`, or as text `stops="1200,-340;346188:3;TrainStation01"`:
  a point, the id of a stop or a building, a prefab name. A building stands for the street beside it.
- A stop of the type within `reach` (40 m) is used again, else a new one is placed by the nearest road, on the side where the point lies. Vehicles
  drive on one side, so the way back needs its own stops across the street. `reach=0` always places new ones.
- It uses the route tool with real clicks (`__line` in `build-helpers.js`): the game must be in front, the simulation may be paused. Before a click it
  checks that the tool holds the right stop, that the path search is over and that the game allows it.
- The reply: `ok`, `line`, `entity`, `stops` (`new` or not), `target`, `max`, `warnings`, `text` from `transit`. Refused: `refused`, `stoppedAt` (index of the
  stop) and `placed`, the new stops that stay without a line.
- Subway stations have one stop per direction: `dump all=["Game.Routes.TransportStop","Game.Routes.SubwayStop"]` lists them. Give the ids in the order of the
  round, out on the right-hand track, back on the other. The helper looks at a platform from the side in the underground view, since the entrance hides it from above.
- No vehicle comes though the depot has some: `why line="Bus 3"` names the cause: no road at the middle of the depot's front, no free vehicle, a track that does
  not join the line's. Every failed call doubles the wait for the next one, up to 255 rounds = 3 hours on the clock (68 s at a true speed 8): after a fix, wait.
- The line starts empty: vehicles come from the depots while the simulation runs. Look at `transit` before you add one, all lines of a type share them.

## A subway

- `SubwayStation01`: 24 x 16 m by a road, platform 200 m long, 20 m deep, along the building's own x axis. A building in the way has to go first (`doze`).
- `SubwayYard01`: 352 x 160 m, road along the middle of its front. Its tracks are four separate groups. Seen from the front, the ends lie 30 m behind the
  middle and closer. The trains stand on the three groups in front; the double track at the back holds none. Connect a group with trains.
- Track: `__net('Double Subway Track', [[x,z,-20],[x,z,-32.5]])`. The third value is the depth below the ground at that point, 50 m at most; the slope limit is 20 %.
  First `engine.trigger('tool.setElevationStep', 2.5)`. Curves: `'SimpleCurve'` with start, corner, end; the corner has to keep to the slope limit too.
- "Overlapping items" below the ground is a tunnel: `net` names it with its height. Leave more than 10 m between a subway and a road tunnel.
- `heights` reads the city that is loaded now. Check with `now` which one that is.

## Building a city from scratch

Helper files, loaded into the page with `br.mjs js ... --with <file>` (or `bridge-call.mjs --inject <file> --force`; `load-save.ps1` puts them back after a
load, see "Helpers after a load" in [calling.md](calling.md)):

- `build-helpers.js`: `__net` (draw a net), `__place` (place an object; both above, "Placing"), `__line` (a transit line), `__doze` (bulldoze with the tooltip Yes),
  `__count`. A new zone that reaches over standing houses of another zone condemns them at once: look where the front row ends first.
- `pm-helpers.js` drives the mod Placemaker (`__pmBuild(recipe, preset, outline)`): about 10 s per zoned grid, the fastest way to a town.
- `cdp-eval.mjs` evaluates JS in one page chosen by a part of its address. The in-game Paradox Mods screen is a second page (`modsui`), and playsets
  are switched there by MouseEvents (Gameface has no `PointerEvent`). Adding a mod to the active playset freezes the game for up to 2 minutes.

What worked and what did not (measured):

- **Read the whole tooltip.** The refusal ("Overlapping items", "Slope too steep", "Not on shoreline") can sit in the middle of `__tips()`.
- **Check tooltips before every click.** A refused click leaves no trace. Read `__tips()` while hovering: it shows "Place" or the
  refusal ("In water", "Overlapping items", "No Road Access").
- **Esc can open the pause menu.** That pauses the sim silently. `__find('Resume Game')` returns `[]` when not paused, and an
  empty array is truthy, so test `.length`.
- **Water buildings.** The river pump refused every off-road placement. A groundwater pump on a short stub road worked first try.
- **Soaks bring the game to the front.** An unfocused game runs 8x at about a quarter of the speed. `soak.mjs` and the `soak` step of
  `sheet.mjs` run `focus-game.ps1` first (`focus-game.mjs`) and print its line. When the focus fails, the run goes on, only slower.
- **Skipping months.** The bridge op `time` with `minutes` moves the clock: 1440 minutes is one month (one in-game day is one month).
  At 8x a month takes about 9 minutes. The date bar shows short month names ("Dec 2026"): a wait loop that looks for "December"
  never ends.
- **A signature-building popup pauses the sim.** Call `popups` and set the speed again in every wait loop.
- **Placing by script needs the game window in front.** Run `focus-game.ps1` first. The sim may be paused.
- **Photo Mode camera.** The bridge `pm` op with `cam` took effect only right after Photo Mode was switched on, with the game focused
  and about 8 s to settle. Later `cam` moves in the same session were ignored, even after off and on; `photo` then wrote identical
  frames. Check each frame before taking the next.
- **Switching the playset in game closes the game** within a minute or two, with no crash dump and no shutdown lines in the log.
  Not always: on 2026-12-02 (1.7.0f1) the SDK switch froze the game for about 2 minutes, loaded the new mod set live and kept
  running. Treat that run as tainted (code mods load once per run) and restart; `start-game.ps1 -Playset` does this for you.
  Plan for a restart after each playset switch.
- **A clock jump moves the clock only.** People, vehicles and services stay where they are.

## A second lift and its trails (learned in the small town, 2026-12)

- **Stations first, then the line** (`__place` twice, then `__skiLift`). A line drawn on open ground gets loose ends; in 1.0.0 to 1.1.3 a top station on more than about 10 % slope cannot join one ("Overlapping items").
- **Look at the summit station before drawing trails.** It keeps the height of its line side: on a steep face it stands on a tall wall. Read `heights` around it and look for a shelf.
- **A lift needs a way in.** `Skiers [graph]` in the mod log and the hub line "no skiers reach it" tell whether a trail leads from the first lift's top to the second base. The link is a trail of its own, drawn from the middle of an existing trail to just before the station.
- **A stroke that starts on a trail's white handle moves that handle** and pulls the trail out of shape. Start between the handles, and never repeat a stroke to preview it.
- **Cat track** (`__track(pts, true)`): the tool's own words give the reason. Keep off lift 1's low rope, off the ground beside stations (10 m and more) and off steep trail crossings; a zigzag on empty ground beside the trails works at once.
- **Natural snow melts in March** at 700 to 900 m on this map: a trail without snowmaking closes, and its lift with it. Judge a new hill in winter.
- **`__resume()`** closes the pause menu. While it is open, no frame op answers (a `seq` times out).
