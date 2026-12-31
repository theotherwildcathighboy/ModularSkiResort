# Filming and photos

Part of the test bridge's reference (quick start and the list of all sections: [README.md](../README.md)). Here: camera paths, overlays, fps, terrain, Move It, wind, names in a photo.

## Names in a photo (r48)

The game gives citizens generated names, and one can match a real person's (r45: a hub frame listed a rider with a tester's surname).
Before any photo that shows names (the hub's rider list, a citizen panel, a chirp), run the check and shoot only on `pass: true`:

```js
await __denyCheck()            // or __denyCheck(["Name"]) to add names for this call
// { pass, riders: [...], flaggedRiders: [{ name, word }], flaggedTexts: [{ text, word }], denyWords, listFound, why }
```

`__riderNames()` returns the rider names the hub's Lifts view shows. `__denyCheck` sends them and every visible text leaf of the page
to the `denyNames` op. The deny list is `%LOCALAPPDATA%\SkiTestBridge\deny-names.txt` on the test machine: one name per line, every
word of a line is denied, `#` starts a comment, words under two letters are ignored. It is local and untracked. Never put a real name
into a tracked file, a test sheet or a commit. With no list and no `extra`, `pass` is false: the check cannot pass without names.
On a flag, change the frame (another lift, a later moment) and check again.

## Filming

Ops for recorded takes (the release trailer, DECISIONS 647). Page helpers: `shots/trailer-helpers.js`. Camera paths are kept as JSON
in `shots/`, one file per shot, so a retake after a game patch is a re-run. Recording is `obs/rec.mjs` (its own README).

### `campath`

An eased camera move on a spline. The pose is set once per rendered frame from real frame time (`Time.unscaledDeltaTime`), so
the move takes `seconds` at any frame rate. `fps` gives each frame a fixed step of 1 / fps instead (frame-locked motion for a
capture at that rate).

- `mode`: `pm` (the Photo Mode camera; the default while Photo Mode is on) or `game` (the normal camera).
- `keys`, at least two. `t` runs from 0 to 1 and rises; without `t` the keys are spread evenly.
  - `pm`: `pos: [x, y, z]` and `at: [x, y, z]` (a look-at point), or `yaw` and `pitch` in place of `at` on every key.
  - `game`: `wx`, `wz`, optional `wy` (the pivot), `zoom`, `yaw`, `tilt`. Zoom blends in log space.
- The position and the look-at point run on a Catmull-Rom spline through the keys. Two keys give a straight line.
- `ease`: `linear`, `in`, `out`, `inOut` (the default), `inOut2` (the softest start and end).
- `props` (`pm` only): `{"Time of Day": [16.2, 17.0]}` moves a Photo Mode property from the first value to the second over the
  move. Any id of `{op:"pm",list:true}` works (`PhotoModeRenderSystem.focalLength` for a zoom).
- `follow` (`pm` only): `{entity: "index:version", offset: [0, 1.5, 0], attach: false}`. The camera looks at the entity's drawn
  position (InterpolatedTransform) plus `offset`. With `attach`, the camera also moves by what the entity moved since the start
  (a tracking shot). The groomers are respawned on every load: find the id again (`__groomers()`).
- While a `pm` path runs, the Photo Mode camera takes no input and is not clamped to the terrain: keep the keys above the ground.
- The reply in `results`: `frames`, `seconds`, `fps`, `maxFrameMs` and `hitches` (frames over 25 ms). A take with a hitch is
  retaken.

Measured on 2026-11-10 (4K, the 83-mod playset, no frame cap): a 5 s Photo Mode path ran 331 frames at 66 fps with a longest
frame of 19.4 ms and no hitch. A path that moved Time of Day from 15 to 19.5 in 4 s had one frame of 33 ms. The normal-camera
path ended on its last key exactly (pivot, zoom, yaw, tilt).

### `glide`

A sequence step. The cursor travels to a point in `seconds`, eased, where `move` jumps. Use it before each `click` of a tool
shot. Measured: a 2 s glide to a world point 1,000 px away arrived within one pixel and the tool raycast hit the point.

### `ui`

`{op:"ui",hidden:true}` switches the whole UI view off (the same switch the `photo` op uses for one frame), so a recording shows
the picture alone. The page may not run while the view is off, so the bridge shows it again by itself: when the sequence that hid
it ends (also on an error or `abort`), and after `seconds` in any case. `photoMode.setOverlayHidden` is a different switch: it
hides the notification icons and the piste map, in or out of Photo Mode.

### `overlay`

`{op:"overlay",hidden:true,seconds:N}` sets `RenderingSystem.hideOverlay`, the switch the game's own screenshot sets
(`ScreenCaptureHelper`). `{op:"overlay",hidden:false}` clears it; `{op:"overlay"}` reads `{hidden, byBridge}`. Use it for every
camera-only take that must show no warning icons, in place of `Deleted` on the icon entities: no entity changes and nothing
goes into a save. Measured on OBS frames (1.6.4f1, 2026-11-10): the icons are gone while it is set and back afterward; an
active tool stays active (the terrain tool read the same before, during and after), where Photo Mode's
`photoMode.setOverlayHidden` forces the Default Tool every frame (`PhotoModeUISystem.OnUpdate`); with `seconds: 4` it was still
set at +2.0 s and off at +4.6 s.

Limits: the same switch hides the piste map (run outlines and names) and the overlays of tools, areas and routes in the
game's code (`OverlayRenderSystem`, `AreaRenderSystem`, `RouteRenderSystem`), so takes of the Lift tool, a run outline, the
Resort Planner, the piste map and the hub over the piste map keep it off. For those, pause the sim and delete only the few
station icons in frame, or frame them out. The terrain tool's contour lines stay drawn while it is set; its brush circle was
not seen in either state (not verified). The `photo` op cannot show the difference: the game's screenshot sets the switch
itself.

### `fps`

The game runs with no frame cap and no vsync on this machine (66 to 78 fps at 4K). `{op:"fps",target:60}` caps it for this run
(measured: 59.7 to 59.8 fps over 6 s).

**A cap at 60 is not enough for a clean recording.** The game's cap and OBS's 60 fps clock are two clocks: a take at
`target: 60` had one duplicated frame about every 0.24 s (82 of 1,189 frames), each one a visible step in a slow camera move.

**Capture mode is the way to record a moving camera:** `{op:"fps",target:30,capture:60}`. Unity then advances game time by exactly
1/60 s per rendered frame (`Time.deltaTime` 0.01667) while the game renders 30 frames per real second. The whole game follows:
the simulation ran 30 steps per real second, and a chair moved 2.51 m/s in real time against 5.02 m/s without it. OBS records at
60 fps and holds each game frame for 1 to 3 of its frames, so no game frame is lost. `node obs/rec.mjs dedupe <take>` drops the
repeats and writes the unique frames as an exact 60 fps clip. Give the `campath` step `fps: 60` in this mode, so the path also
moves by 1/60 s per frame. Measured: a 25.6 s recording gave 769 unique frames (25.6 x 30 = 768), holds of 1, 2 and 3 frames
only, and a 6 s path was 360 frames. Recording takes twice the clip's length. Put `{op:"fps",target:-1,capture:0}` back after
the take. A locked camera (a time-lapse) does not need this mode.

### `terrain`

Small brush edits for staging, with the game's own terrain tool and real input. The limits are in the code: brush size 1 to 10,
strength 0.35 or less.

1. `{op:"terrain",action:"begin",prefab,size,strength,height,wx,wz,r,snapDir,log,note}` reads the base heightmap texels around the
   point (`r` meters, default size x 2 + 12) and saves them as `<snapDir>\<id>-before.json` (bit-exact, 16 bit). Then it activates
   the terraforming prefab and sets the brush. `height` is the target in world meters (Level and Slope).
   Prefabs: `Terrain Level Tool`, `Terrain Soften Tool`, `Terrain Shift Tool`, `Terrain Slope Tool`.
2. The stroke is input: `move` to the point, `down`, `wait` some frames, `up`. Several strokes may follow one `begin`.
3. `{op:"terrain",action:"end"}` saves `<id>-after.json`, compares, appends one row to the `log` file (position, tool, size,
   strength, target, the largest raise and lowering, changed texels, the note, the snapshot) and leaves the tool.
4. `{op:"terrain",action:"undo",file:"<id>-before.json",log}` writes the snapshot back into the base heightmap, verifies it by a
   readback (`mismatches` must be 0) and runs the game's own change notifications (the ski mod's `HeightmapWriter` recipe).

`__terr` (trailer-helpers.js) runs steps 1 to 3 for a list of points. Check every edit from a low camera before the next one.

**Leave Photo Mode before any tool work** (`__pmOff()`). While Photo Mode's overlay-hidden flag is set, the game forces the Default Tool
on every frame: the terrain tool then paints nothing and the edit logs a row with 0 changed texels (it cost two empty edits in
the staging pass of 2026-11-10).

Measured on 2026-11-10 (this map: 4,096 x 4,096 texels of 3.5 m, height step 0.0625 m):
- One Level stroke, size 10, strength 0.3, held 20 frames: 4 texels changed, +0.56 / -0.13 m. So a size 10 brush touches about
  four texels, and a pad needs a grid of strokes about 4 m apart.
- A 12 m pad: nine Level strokes of 25 frames (17 texels, +1.50 / -0.81 m), then eight Soften strokes of 15 frames at strength 0.2
  on a ring of 9 m (23 texels). The pad's center cells stand within 0.2 m of the target, and a low photo shows no shelf.
- Undo of the first stroke: 0 mismatches, and the CPU heights read the old values again.

### Move It: "To Terrain Height"

A building that sits in the ground or floats is fitted with Move It's own tool, driven with real clicks (no call into Move It):
its toolbar button (`MoveIt_Off.svg`), a click on the building, Toolbox, "To Terrain Height". `__moveItToTerrain(x, y, z)` does
these steps and returns the height before and after. Measured (Move It 0.5.16): the Swanky Summit Lodge went from y 1,094.98 to
1,098.15, the terrain height at its center, with the same entity and no game error. The building then stands at the height of its
center: on a slope its uphill side is still in the ground, and that part is a `terrain` job (Level strokes along the uphill wall).
Move It is a staging tool. Nothing in Modular Ski Resort needs it.

### Fitting a building: the goal (owner, 2026-11-10)

- Goal: every building reads as built into its slope. Each level's doors, decks and stairs meet the ground where a person would
  step out. Nothing hangs in the air. Raw foundation or concrete shows only where the design means it to (a walk-out lower level,
  a deck on posts), never as a big bare block.
- Method: level both sides as each building needs. Cut a little on the uphill side and fill on the downhill side, in small blended
  strokes. For multi-level huts with decks, fit each level to its own ground line: the upper entry flush uphill, the lower deck or
  walk-out meeting the downhill ground. This is a goal with judgment, not a fixed rule.
- "To Terrain Height" fits the center, so on a slope the downhill side floats after it (the proof above left the lodge's downhill
  foundation block fully exposed, with air under its outer corner).
- After each fit, check all four sides from a low camera (2 to 4 m up, about 30 m out) and keep a four-side contact sheet. Judge it
  against the goal. When unsure, list the building for the owner's touch-up rather than force it.
- The same holds for station pads and lots: an edge meets the ground, it never stands out of it as a wall.
- Kept: brush size 1 to 10, strength 0.35 or less, a snapshot and a log row per edit, no shelves and no wall-like cuts.

### `wind`

The lift carriers sway with the wind map (`WindSystem`), which the wind simulation feeds every 512 simulation frames. Setting
`constantWind` alone showed no change at a lift after one game hour (the simulation follows its boundary pressures slowly).
`force: true` writes the velocity into every cell, so the next map update shows it. Both values are saved with the city: put the
default (0.275, 0.275) back before a save, or do not save.

**A city whose `constantWind` is (0, 0) has a broken wind map.** The game normalizes that value, so every cell becomes NaN. Then the position of
a hail storm is NaN too, and the storm wrecks cars in the whole city at once. Check a test city once: `{op:"wind",wx:0,wz:0}`. When `at` is NaN,
`{op:"wind",x:0.275,y:0.275,force:true}` repairs it (velocity and pressure of every cell).

Measured on 2026-11-10 at the Summit Express (a detachable quad chair, tilt from plumb sampled for 6 s): with the save's own wind
(strength 0.23) the chair swung over 2.1 degrees across the line and 5.0 degrees along it. After `{op:"wind",x:0.5,y:0.5,force:true}`
the map read 0.71 within 11 s, and the chair leaned 2.5 degrees with a swing of 2.4 degrees across and 6.2 degrees along. The forced
wind fell to 0.70 in the next 8 s.
