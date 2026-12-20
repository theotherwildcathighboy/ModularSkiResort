# SkiTestBridge: a dev-only helper for driving in-game tests

This is a separate local mod. It is not part of Modular Ski Resort. It never goes into the publish upload (the project refuses
`Publish`). `SkiResortMod.dll` does not change, so a driven test runs the build that ships. Without `--uiDeveloperMode` on the
game's command line, it registers nothing.

It adds what the gameface MCP lacks: real mouse and keyboard input at world positions, camera control and ECS state as JSON.

## Install

With the game closed, from this folder:

```powershell
dotnet build -c Release
```

That deploys to `<Mods>\SkiTestBridge`. Set the Steam launch options to `--developerMode --uiDeveloperMode`. The mod log is
`SkiTestBridge.log` in the game's Logs folder. Its first line says Active or Inert. To remove the mod, delete `<Mods>\SkiTestBridge`.

The build compiles a source stamp into the DLL (r55, csproj target `SkiBridgeStamp`): the last commit that changed a `*.cs` file or
the csproj, with `+` when those files have uncommitted changes. `tools\deploy-check.ps1` checks 9 and 10 (`bridge`, `bridge-log`)
compare it with the checkout and the bridge log. Run deploy-check before a bridge session. A STALE `bridge` line means: rebuild the
bridge with the game closed. A bridge built before r55 has no stamp, so file times decide for it.

### Starting the game without the launcher

Do this only where the owner has allowed a restart. The Steam URL opens the Paradox Launcher. A direct start skips the launcher,
but it needs the Steam variables. Without them, the game logs a NullReference in `AssetDatabase.PopulateFromDataSource` in a loop
on a black screen.

Start it with `tools/start-game.ps1`. It first copies the previous start's logs (Player.log, Logs\*.log) to
`<game user data>\LogArchive\<time>_<label>\`, because every start overwrites them. Then it starts the game as below. It keeps
the last 40 archive folders. `-NoStart` only archives (exit 1 = the game already runs). `-Editor` starts the Editor
(`--startEditor`, for imports and the `package` op). Before the start it turns Gameface live reload OFF (`live-reload.ps1 -Off`,
see "Turning live reload off"); `-LiveReload` leaves the file as it is.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools/start-game.ps1 -Label "<session> <why>" -Playset "MSR Base Test"
```

**Always pass `-Playset`.** The game boots into the last active playset, so a test without it can run on the wrong mod set
(2026-12-02: a "MSR Base Test" smoke came up on "Standard Mod Set"). With `-Playset` the script waits for READY, checks the playset
through the game's SDK (`tools/playset.ps1 -Action Ensure`), and on a mismatch switches, waits for the game to close and for Steam's
cloud upload (or, when the game keeps running with the new mods loaded live, quits it through the page first), starts again and checks once more. It returns at READY (exit 0) or names the failure (4 no READY, 5 the game did not
close, 6 still wrong). A switch costs one extra boot (about 2 to 4 minutes). The bridge must be in the target playset.

What the script runs (reference; do not start the game without the archive step):

```powershell
$env:SteamAppId="949230"; $env:SteamGameId="949230"; $env:SteamOverlayGameId="949230"; $g="C:\Program Files (x86)\Steam\steamapps\common\Cities Skylines II"; Start-Process -FilePath "$g\Cities2.exe" -WorkingDirectory $g -ArgumentList "--developerMode","--uiDeveloperMode"
```

Port 9444 opens after 1 to 2 minutes. The window then has no focus, so input does not reach it (WScript `AppActivate` returned False).
To bring the window to the front, run exactly this command (a permission rule allows it; exit 0 = in front, 1 = no game,
2 = focus failed):

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File tools/testbridge/focus-game.ps1
```

From a worktree, give the main checkout's script by its absolute path in the same form (the user-level rule names that path).
Do not paste the inline recipe below: the auto-mode classifier refuses it. It is kept as the reference for what the script does.

```powershell
Add-Type @"
using System;using System.Runtime.InteropServices;
public class W{[DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);[DllImport("user32.dll")]public static extern bool ShowWindow(IntPtr h,int c);[DllImport("user32.dll")]public static extern void keybd_event(byte k,byte s,uint f,UIntPtr e);}
"@; $h=(Get-Process Cities2).MainWindowHandle; [W]::keybd_event(0x12,0,0,[UIntPtr]::Zero); [W]::keybd_event(0x12,0,2,[UIntPtr]::Zero); [W]::ShowWindow($h,9) | Out-Null; [W]::SetForegroundWindow($h)
```

## Keep tests fast

Do not work in the order screenshot, move, screenshot. One `game_eval` should run a whole test:

1. **Aim with world coordinates**, not by looking at pixels. A `move` takes `wx` / `wz` and projects them on the frame it runs.
2. **Batch.** A `seq` runs camera, moves, clicks, keys and checks in one call, frame-accurately.
3. **Wait on results.** `waitFor` watches an ECS query, so there are no guessed delays and no polling calls.
4. **Check data.** `hover` says what the tool hit. `dump` reads components. The hub bindings and DOM give the UI text.
5. **Screenshot only for what data cannot say**, at the end of a sequence (Alt+F1).

## Calling it

Through the gameface MCP, `game_eval` with `awaitPromise`:

```js
engine.call("skitest.cmd", JSON.stringify({ op: "status" }))
```

Every reply is a JSON string with `ok`, and `error` when `ok` is false (the mod's own exception type and message, unwrapped from a reflection call). An op that held the main thread over 50 ms also carries `opMs` and writes one log line.

| op | Arguments | Result |
|---|---|---|
| `status` | | game mode, `ready` (see "Wait for ready"), focus, screen, cursor, tool, camera, sim speed, date, money, climate, sequence |
| `ready` | | the readiness gate alone: `ready`, `quietFor`, `parts` (state, mode, mods, vt, tasks, ui), `pageLoads`, `sinceMode`, `sincePageLoad` |
| `settings` | optional `textScale`, `width` + `height`, `displayMode` (`Fullscreen`, `FullscreenWindow`, `Window`) | sets them through the options menu's setters and Apply, without its confirmation dialog. r10: a `width` without a `displayMode` switches borderless (`FullscreenWindow`, which takes the desktop size and ignores the width) to `Window`; r11: exclusive `Fullscreen` too (slot 5 Player.log: the game refused 1920 x 1080 in exclusive Fullscreen on this monitor and kept 3840 x 2160), and after Apply the op calls `Screen.SetResolution` itself when the screen still differs. The screen changes at the end of the frame: read `innerWidth` / `innerHeight` again after 2 s. The reply has `modeNote` and `settleNote`. 1080 checks: `settings` {width: 1920, height: 1080}, wait 2 s, check `innerWidth` is 1920, test, then `settings` {width: 3840, height: 2160, displayMode: "FullscreenWindow"} (or "Fullscreen", the mode the op reported in `modeNote`) to go back The page applies a text scale only through its own `--fontScale` / `--fontScaleChange` (vanilla `FR(e)`: `e` and `e - 1`): set those two CSS vars on `document.documentElement` in the same test. The game saves both into `Settings.coc`: back it up and restore it with the game closed |
| `modsetting` | optional `name`, `value` | test slot 6: reads (no `name`: every property) or sets one property of the ski mod's live settings object (`SkiResortMod.Mod.Settings`, the object the Options page edits), then calls its `Apply()` (no file write by the op). Enums by name (`European`, `Metric`), bools, ints, floats. The game writes its settings at the quit: back up and restore the settings files around a slot (`TestBridgeSystem.ModSetting.cs`) |
| `roads` | optional `x0`, `z0`, `x1`, `z1` (world m) | test slot 7 (T352D B-1): every road edge with a curve end in the box, in the panorama scene's extras.json `roads[]` form: `widthM`, `kind` (highway / major / small as the mod's snapshot classes it), `highway`, `name` (the aggregate's rendered label name, "" when none), `pts` every 12 m, plus `prefab`, `edge`, `speedMps`. Read-only (`TestBridgeSystem.Roads.cs`) |
| `hazard` | `action`: `read` (optional `names`), `storm` (`precip` 1.0, `tempC` -12, `from` -11, `hours` 12), `calm`, `rearm` (`hours` 24), `pass`, `slide` (`trail`: a name or `index:version`; `dry`), `close` (`trail`, `on` true), `climate`, `destroy` (`id`), `destroyCheck` (`id`), `disasters` (`on`), `cloud` (`rumble`, `scale`) | test slot 8 (T354a / T354b, `TestBridgeSystem.Hazard.cs` header): `read` is SkiHazardSystem by reflection (per trail the memo, the reason and the saved SkiTrailHazard; per area danger, coverage, patrols; debris-closed lifts; counters). The rest are forced states, never save after them: `storm` writes the year climate table the hazard pass reads and, r14, the written hours of the last 24 into the ski-day powder ring (the powder and the rush see it; it ages out after 24 h; `calm` puts both back; the game's own snow is the `climate` op's), `close` is the player's Close on a trail (FlagClosed through TrailSystem.RequestFeatures; `on` false opens it), `climate` returns the year table as a fixture CSV (tests/ResortBatch/fixtures/climate format) with the snow line's base, lapse and freezing point, `rearm` moves every arm frame back so written past hours count, `pass` runs a pass at the next update, `slide` runs the real occupancy check and then the real slide past the dice (an occupied trail does not slide), `destroy` queues vanilla Damage + Destroy on one building (r16: it refuses a Temp, Deleted or already Destroyed building, replies the building facts (Owner chain, geometry flags) and watches it for 120 UI frames: one bridge log line says Destroyed set, set and removed again, or never set; `destroyCheck` replies that record), `disasters` sets the city's Natural disasters. Slot 9: `storm` takes `cloud` (also writes the hours' cloudiness) and `replan` (default on with `cloud`: the storm plan of T354e is built again, so a lift hold can be staged: `{from: 0, hours: 3, precip: 1, cloud: 1}`); `forget` drops the saved originals after a fresh load; `read` adds `storm` (level, held base stations, counters, the plan around the hour); the `cloud` action (1.1 T357) sets the avalanche cloud's look-test knobs (memory only: the rumble, a base-scale multiplier; r16: one graph, WaterVaporHugeVFX, so no graph knob) and replies its census and last summary; a `slide` reply carries its cloud summary as `cloud` |
| `chairdump` | optional `log` (default true) | test slot 10: ChairPinSystem's ride-view counters by reflection (`m_RiderRevision`, `m_DiagRideSkips` = sameRideView, `m_DiagRideReorders` = reorderedRideView, `m_DiagRebuilds`), and with `log` the developer tab's full chair dump in the mod log (reason "bridge chairdump"). Read-only (`TestBridgeSystem.ChairDump.cs`) |
| `trailMap` | `action`: `dump` (default; optional `dir`, an absolute folder created if missing, and `name`, a bare file name, default `trailmap-<yyyyMMdd-HHmmss>`) or `read` | r17: the hub's `trailMap` payload exactly as the UI last received it (the binding guard's last good payload, rendered as JSON; the op pushes the binding once first). `dump` writes it indented to `<dir>\<name>.json` (default dir `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\SkiTestBridge\field`; point `dir` at the slot's field folder, `docs\research\field\<date>`), `read` replies it inline as `trailMap`. Both reply `open`, `view`, `trails`, `lifts`, `bytes`. Needs the trail map open in the hub (it builds only while open), else an error. Read-only (`TestBridgeSystem.TrailMap.cs`). Replay: see "Replay a field map" |
| `hover` | | cursor (Windows and game), `mouseOverUI`, active tool and prefab, what the tool raycast hit |
| `photo` | `name` (a bare file name), optional `dir` (an absolute folder, created if missing), `ui` | hides the UI and saves a natural-color 3840 x 2160 PNG with Photo Mode's call, HDR on or off, to `<dir>\<name>.png` (default dir: `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Screenshots`). It replies with `path`, written a frame later. Point `dir` at the folder the test reports from. Use this op to take shots |
| `pm` | `on`, `cam`: `{x, y, z, at: [x, y, z]}` or `yaw`, `pitch`; `set`: `{id: number or null}`; `list`, `group`, `reset` | Photo Mode through the panel's own properties. `list` gives ids and ranges (`focalLength`, `lensShift`, `iso`, `Roll`, `Time of Day`, ...). A null disables an override. Leave Photo Mode with `on:false` before you use the `camera` op |
| `project` | `wx`, `wz`, optional `wy` | client pixel. `safe` is false when off screen or in the edge-scroll band |
| `camera` | optional `wx` + `wz`, `zoom`, `yaw`, `tilt` | camera state. It is applied on the next frames, so follow with a `settle` step |
| `sim` | optional `speed` (0 pauses) | speed and frame index. A speed op replaces anything still pending. While the game holds the sim (pause menu, dialog, window without focus) the reply has `held: true`, the speed reads 0 and the new speed applies when the hold ends |
| `time` | `minutes` | advances the game clock (the dev menu's `DebugAdvanceTime`). The reply is the new time, also while paused. Citizens age across the jump with no sim frames to serve them: repeated jumps accumulate deaths and hearse icons, so never judge city health after them |
| `money` | optional `add`, `unlimited` | new balance |
| `tool` | `prefab`, optional `mode` (`Straight`, `SimpleCurve`, `ComplexCurve`, `Continuous`, `Grid`, `Replace`, `Point`) | active tool. No `prefab` returns to the default tool. For setup: a test of the hub or toolbar clicks the real buttons |
| `prefabs` | `match` (part of a name) | matching prefab names and classes |
| `unlock`, `milestone`, `demand` | | the dev menu's Unlock all, Next MS and Unlimited demands |
| `tiles` | | unlocks every map tile (`MapTilePurchaseSystem.UnlockMapTiles`) |
| `heights` | `x0`, `z0`, `x1`, `z1`, `step` | terrain height grid, `min`, `max`. Use it to pick test sites by slope without a screenshot |
| `snow` | `points` (`[[x, z], ...]`) and/or a grid `x0`, `z0`, `x1`, `z1`, `step` (at most 4,096 points) | the game's own snow depth (m) per point from `SnowSystem.SnowDepth`, plus `count`, `meanM`, `maxM`, `shareOpenBar` (at or above 0.91 m) and `shareKeepBar` (0.30 m). One 4 MB readback per call. Read-only |
| `runSnow` | optional `step` (m, default 8), `limit` (default 200), `entity` (an index) | the hub's run rows (`openState` 0 closed, 1 patchy, 2 open; `snowPct`, `estimated`, `depthCm`, `gunWhy`, `openFactor` (the multiplier), `snowGap` (T268: 0 none, 1 bottom, 2 partway, -1 on a build without it)) next to `game`: the game's snow on a grid inside each run's outline (`count`, `meanM`, `maxM`, `shareOpenBar`, `shareKeepBar`, `center`). The rows refresh only while the hub panel is open. Read-only |
| `runSnow` with `cm` | `cm` (0 or more, the depth every run reads) | r10 write form (`TestBridgeSystem.RunSnowSet.cs`), test only, never save after it: sets the hub's run rows to `cm` for every run. It overwrites each entry of `SkiSnowInjectionSystem.m_RunSnow` (Measured, Open at 91 cm or more, else Closed, share, mean depth, snapshot frame = now) and every cat track's made pack `m_TrackMade` (eight cells). The game's own snow texture is not touched: run `summer` first (removeSnow) so the next measure-only readback agrees. The rows follow at the next stats rebuild (the hub panel must be open). Summer soak: `summer`, `runSnow` {cm: 0}, run 12 game hours at 8x with no open run, then read the area's `seasonHint` (4 = off-season) and open the Today card |
| `upkeep` | | what the mod bills right now: `monthlyRate`, `runs` and `tracks` by feature (`Snowmaking`, `Grooming`, `Lights` per month, and their hectares), `debited` since the load, `monthFrames`, `idle` (reflection on `SkiRunUpkeepSystem`) |
| `dayLedger` | | the resort day ledger (`SkiResortDaySystem.DevRead`, reflection): `ready`, `sinceLoad`, the hook and pass [cost] numbers, and `rows`, one per area: `skiers`, `levels` (4), `noLevel` (4), `missingLevel`, `boarders`, `residents`, `tourists`, `rides`, `liftsRidden`, `verticalM`, `lessons`, `levelsGained`, `lastBoardMinute`, `groomed` / `groomable`, `newSnowCm`, `openTrails`, `events`, `moreEvents`, `yesterday`. The same numbers the `skiDay` binding sends. Read-only |
| `dayKill` | | test slot 3 (D3): forces ONE real exception inside the day ledger's NoteSkier hook (the station map field is null for one call, then put back), so the kill switch runs as in play: one `!!!` line, the ledger off until the next load. Refused while the ledger is not ready. Replies `readyBefore` / `readyAfter`, `disabledAfter`, `mapRestored`, `escaped` (null when the hook caught it). Nothing is saved |
| `lodgeSeats` | | r9 (test slot 3 H): the Lodge seats fold's numbers (`SkiDayLunchShareSystem.DevRead`, reflection). `frame`, `paused`, `fresh` (the numbers come from the paused read, the info panel's own call), `readFrame`, `seatAgeFrames` (sim frames since the lunch system read them), `shownAt` / `shownAgeFrames` (since the numbers the hub fold shows were read; -1 before the fold was built), `revision`, and `lodges`: `lodge` (entity index), `seats`, `inside`, `skiers`, `fullest`, `fullestMin`, `perMonth`. Read-only |
| `summer` | optional `date` (normalized, default 0.55 = mid July), `removeSnow` (default true) | test slot 4: puts the game in summer on its own paths (`TestBridgeSystem.Summer.cs` header, decompile 1.7.0f1): the calendar moves in whole game days (one game day is one month) to the month of `date` with the hour kept (`TimeSystem.DebugAdvanceTime`), the `climate` overrides go back to the simulation (season and temperature from the climate prefab), and `removeSnow` runs the debug menu's "Remove snow" (`SnowSystem.DebugReset`); then the mod's own snow goes too (`runSnow` false skips it): the legacy run entries and cat track packs (`runEntries`, `trackPacks`) and the 1.1 trails' per-segment snow (`TrailSnowSystem.DevClearSnow`: made pack and natural snow 0, Closed; snapshots from before the op no longer feed the trails). The reply counts them (`trailsCleared`, `trailDeepestCmBefore`) and carries the trails' self-check (`trailSelfCheck` {pass, failures, detail}: every trail read back through GetRunSnow Closed at 0 m, its saved buffer 0 mm, its open bit off). Replies the date, month, season and temperature before and after. The ski area turns off-season only after 12 game hours with no open run (run the sim at 8x). Never save after it |
| `ledgerAdd` | `lessonIncome` (credits, > 0), optional `sign` (entity index) | test slot 4: adds lesson income to the month in progress of the mod's ledger (`SkiResortLedger.AddLessons`, reflection), so the hub's NetMonth reaches the short money form (from 1,000,000). Replies the lesson income before and after. The ledger is saved: never save after it |
| `looks` | `action`: `state`, `lights` (`building`, `from` (default SkiPisteFloodlightLow), `to` a prefab name or reset, `yaw`, `dy`), `mesh` (`prefab`, `from`, `to` a mesh prefab name or reset, `updated`), `reset` | r18 look A/Bs (1.1 T304 / T305). `lights` points a building prefab's SubObject rows at another prop and stamps Updated. `mesh` points an object prefab's SubMesh rows at another RenderPrefab and stamps BatchesUpdated. Memory only: never save after it; `reset` puts it all back. r21 removed `spray` (T323 keeps the vapor, the SkiSnowGunSpray prefab is gone) and `rock` (OPP #6 closed). Header of `TestBridgeSystem.Looks.cs`, slot steps in docs/research/1.1/R18-LOOKS-REPORT.md |
| `windows` | `action`: `read` (optional `prefabs`, `all`), `set` (`ids`, `presence` 0-255), `textures` (`match` substrings), `lights` | 1.1 r23 lit night windows. `read`: per building its vanilla CitizenPresence, `Illuminated`, max workers and the `_Win` lit share y = (0.2 + presence x 0.8 / 255) x lightFactor. `set`: forced presence (pause the sim first; never save after it). `textures`: loaded textures by name with size, plus Unity texture memory. `lights`: the mod's SkiBuildingLightsSystem last pass (inputs and target per building). Header of `TestBridgeSystem.Windows.cs`, results in docs/research/1.1/R23-WINDOWS-PLAN.md section 7 |
| `errors` | optional `clear` | game errors and exceptions since the last clear, with `serial`. It includes mods whose errors never reach a dialog |
| `climate` | optional `prefab` (a climate prefab: the city's climate, a saved value, so on a throwaway run only); any of `date`, `temperature`, `precipitation`, `cloudiness` | a number overrides the value. `null` returns it to the simulation |
| `dump` | `all`, optional `none`, `show`, `limit` (default 50), `bufferLimit` (elements per buffer, default 50) | match count and rows with prefab name and the `show` components |
| `entity` | `id` as `"index:version"`, optional `only` | component names, with values for `only` (all when absent) |
| `perf` | `action`: `start` (`label`), `read`, `stop`, `memory`, `modSystems` (optional `enabled`, `match` regex), `systemCost` (`samples`), `systemCostRead` | frame times (fps, mean, p50, p95, p99, max, and `worst`: the 5 slowest frames as [ms, seconds after start]), sim frames per second and GC counts of the window. `memory`: Unity allocated / reserved, managed (GC), the Mono heap size and the part in use (`monoHeapMb`, `monoUsedMb`, test slot 5), entity count, vsync. Switches the ski mod's systems (or those matching) for an A/B on a throwaway save. `systemCost` times one extra run of each mod system, also on a throwaway save. It skips (reply `skipped`, one bridge log line) every system that also runs outside the per-frame phases (Deserialize, Serialize, ApplyTool, the prefab and load phases: a load clear or a retrofit there would change the city) and every system no phase runs (another system drives it) |
| `comp` | `id`, optional `remove`, `add` (component names), `eff` (`{factor: value}`), `clearIcons`, `updated` | edits one entity in that order and replies with `util` |
| `util` | `id` | a building's consumers, road edge, efficiency factors, icons by prefab name, jobs |
| `offgrid` | optional `add`, `remove` (ids), `clear`, `clearEvents` | prototype of switching road-only services off and on with the road edge. It lists the watched buildings and every switch with its sim frame |
| `prefabFlags` | `prefab`, optional `clear`, `set` (`BuildingFlags` names) | edits a prefab's `BuildingData.m_Flags` for this run of the game |
| `autosave` | optional `on` | switches the autosave system for this run of the game, so a test on a save does not prune real autosaves |
| `saveTarget` | optional `name` (`Local`, or a name from `available`) | the target the pause menu's Save Game writes to (UserState.lastCloudTarget). It replies with `previous`, `target`, `available`. The save helpers use it and restore `previous` after a save |
| `saveat` | `action`: `start` (`name` = `bridge...`, `transferring` N default 2, `every` 3, `timeoutSeconds` 300, `pause` true, `resume` true), `status`, `cancel` | T327: waits until `SkiCarrierSystem.DevRead` reports `transferring >= N` (0 = save at once), stops the sim in that frame and saves to the Local target with the game's own save call, under a `bridge*` name only. `status` reads `phase` (waiting, saving, done, failed, timeout), `transferringAtTrigger`, `simFrameAtTrigger`, `exists`. See "Save at an instant" |
| `trains` | `x`, `z`, optional `r` (default 400), `maxDeg` | gate G8 of the pitched sheave trains: per line tower with a `Train` bone near (x, z), the pitch the bone shows (relative to rest, nose up along +z, and null when far from the camera) against the analytic hanging-lane end slopes of the rope lanes on its anchors, and the worst difference |
| `campath` | `seconds`, `keys`, optional `mode` (`pm`, `game`), `ease`, `props`, `follow`, `fps`, `snap` | an eased camera move on a spline, as a one-step sequence. See "Filming" |
| `ui` | `hidden`, optional `seconds` (default 60, at most 900) | the whole UI view off or on. It comes back by itself after `seconds`, and when the sequence that hid it ends |
| `terrain` | `action`: `begin` (`prefab`, `size` 1 to 10, `strength` 0.35 or less, optional `height`, `wx`, `wz`, `r`, `snapDir`, `log`, `note`), `end`, `cancel`, `undo` (`file`, optional `log`), `read` | a small terrain brush edit with a bit-exact snapshot before and after, an undo and a log row. See "Filming" |
| `wind` | optional `x`, `y`, `force`; optional `wx`, `wz` | sets `WindSimulationSystem.constantWind` (default 0.275, 0.275). With `force`, it also writes that velocity into every cell of the wind simulation. Both are saved values. It reads the wind map at a point. See "Filming" |
| `fps` | optional `target` (-1 = no cap, or 24 to 240), `capture` (0 = off, or 24 to 240) | `Application.targetFrameRate` and `Time.captureFramerate` for this run of the game. Not game settings, not saved. See "Filming" |
| `overlay` | optional `hidden`, `seconds` (default 120, at most 900) | the game's own hide-overlay switch (`RenderingSystem.hideOverlay`): notification icons and the piste map are not drawn, nothing is deleted, the active tool stays. It turns itself off after `seconds`. No argument: the state. See "Filming" |
| `pointer` | optional `hold`, `seconds` (default 120, at most 900), `x`, `y` (screen pixels from the top left, default the center) | a game-side cursor without window focus: each frame it sets the game's focus flag (`InputManager.OnFocusChanged(true)`), `mouseOverUI` false and the InputSystem mouse position. Systems that read the cursor (the tool raycast, the slope overlay) then see it at that pixel. No OS input, no clicks or keys. It ends after `seconds` or on `hold: false`. No argument: the state (`held`, `mouseOnScreen`, `mouseOverUI`, `appFocused`, `mousePosition`). To start it, pass `hold: true` (without it, the call only reads the state). Never park it on a screen-edge pixel: the game edge-scrolls the camera and every `__aim` misses. To keep the hover outline off a photo subject, park it at the top center (1920,160). See "Rules of use" |
| `signs` | `action`: `state` (default) | Hand-placed trail signs, read only. `changesThisLoad`, `revision` (PlacedSignSystem), `signsArmed`, `activeKind` (the hub), `tool`, `toolPrefab`, `toolMode`, `toolColor` (the object tool), `prefabs` (per sign prefab: `loaded`, `cost` from its PlaceableObjectData, `placed`), `discByColor` (placed European discs per MeshColorVariation number, 1 green to 5 route). Arm a kind with the trigger `skiResort.placeSign` (a kind id), then place with `seq` `move` + `click` |
| `lvstub` | none | The fixed-grip base stations' LV service after the r142 pole move, read only. Per `SkiBaseStationBuilding`: the live prefab rows (`prefabPole`, `prefabStub`, `prefabRiser`, `prefabIsOld` = the game copy is still the 1.0.x one), `stub` (`spot` new / old / elsewhere in the station frame, `startLocal`, `endLocal`, `curveNodeGapM`), `risers` (each riser lane's `spot`), `foreignEdges` (each player LV edge at the stub: `curveNodeGapM`, its wire lanes' `toInsulatorM`, `landed` within 0.3 m, `onOld` = still on a 1.0.x insulator). Totals `fgBases`, `stubNew`, `stubOld`, `wires`, `wiresLanded`, `wiresOnOldInsulators`, and LvStubMoveSystem's `lastLine` / `lastCounts` |
| `worldpick` | `action`: `state` (default), `aimCim` (optional `body` "i:v"), `aimTrail` (optional `run` "i:v") | World pick, read only. `state`: SkiWorldPickSystem counters (`clicks`, `vanilla`, `cim`, `trail`, `panelCloses`, `misses`, `hoverTests`, `maxClickMs`, `maxHoverMs`), `selected` + `selectedPrefab` (ToolSystem.selected), `panel` (SelectedInfoUISystem.selectedEntity), `activeTool`, `hubOpen`, `hubPicks`, `worldPickSeq`, `shownArea`, `hovered`, `worldHover`, `lastTrigger`. `aimCim`: the visible rider on screen nearest the screen center, its torso point `wx` / `wy` / `wz` and `client` pixels (pause the sim first so it holds still). `aimTrail`: a terrain point where the mod's own outline pick answers that run (`run`, `gate`, `name`, `isTrail`, `kind`, `areaM2`, `wx` / `wy` / `wz`, `client`). Feed `wx` / `wy` / `wz` to a `seq` `move`, then `click` (real input: focus the game first) |
| `package` | `list` (absolute path of `tools/shipped-prefabs.json`), optional `dry` (default true), `main`, `show`; or `status` | the Editor's package step for the release `.cok`, without the hand selection. See "Packaging the release .cok". It never uploads |
| `loadcheck` | `action`: `begin` (`save`, a label), `report` (`month`, default true; `speed`, default 8; `motionFrames`, default 300; `monthTimeoutMinutes`, default 45), `status`, `census` | the machine half of the old-save checklist. See "Old-save load check" |
| `seat` | `action`: `seat` (`n`; `on`: `chairs` (default), `anchors`, `skis`; `perCarrier`, `perAnchor` 16, `at`, `walkers`, `spawn`, `mark`), `read`, `release`, `gear` (`prefab`, `per` 2) | synthetic custody riders for the 1.1 tests. See "Custody riders" |
| `rider` | `action`: `seat` (`n`, `on`: `chairs` / `line`, `rideOn` true, `claim` true, `at`), **`dayline`** (`lift`: a base station `"index[:version]"` as `rider day` and `skier graph` print it, or `i`; `n` 8; `at`; `hours` 6), `read`, **`partylist`** (test slot 4: every family in custody with its members, custody state, host, vehicle, boarded age and position; read-only), `day`, `close` / `open` (`i`), **`lunch`** (`mode`: 0 follows the Option, 1 forces the lunch break on, 2 off; kept for the session; replies the lunch read), **`lunchread`** (T351a: the links, per lodge seats / ours / present / lunches today, the lunch counters), **`lunchseats`** (r102: per lodge its deck seats, props, seats a town visitor can reach, lunchers seated / inside / walking in, held seats, drawn / notDrawn, `maxDrawnGapM`, `anchorGapM`, `anchorBoundsGapM`, `maxStaleSeatM`, `seatsGone`; the deck counters), **`lunchlinks`** (test slot 7: every station's lunch links with the mod's `distM`, the plan distance and the in-reach set), **`lunchthrow`** (`site`: decide, end, release, event, hostcheck, retire, adopt; the next pass there throws once, critique H2: the lunch break turns off, custody stays on), `release`, `hold`, `follow`, `vanish`, `leisure`, ... | 1.1 custody riders on the production API (`TestBridgeSystem.Rider.cs` header lists every action). `dayline` (wave 4, for the T317 transfer test): `n` DAY riders into that one lift's line, never ride-on (claimed to the nearest lodge of ours, a Leisure added when the citizen has none, ending in `hours` game hours), taken in by `SkiRiderSystem.DevSeatDayInLine` as the arrival intercept takes a day skier: they ride up, ski or transfer at the top and lap. Reply: `base`, `seated`, `refused`, `walkers`, `spawned`, `lodge`, `leisureAdded`, `until` |
| `chirp` | `action`: `fire` (`kind`: a chirp kind or `all`, default `all`), `list` (`n` 30), `read` | 1.1 T321 vanilla chirps of the ski areas (`TestBridgeSystem.Chirp.cs` header). `fire`: `SkiChirpSystem.DevFire`, past the Options toggle and the rate rules. `list`: our chirps in the world, newest first (prefab, sender, life-path entry, links, variant, text, frame). `read`: the rate book (`SkiChirpSystem.DevRead`) |
| `patrol` | `action`: `read` (default) | 1.1 T319 ski patrol sweep at closing (`TestBridgeSystem.Patrol.cs` header): `SkiPatrolSweepSystem.DevRead`. Areas (phase, windows), patrollers (stage, lift, trails swept, workerKept, hadHome, home), trail states, workersKept / homesKept, custody and carrier counters, pass cost |
| `fixture` | `action`: `register`, `spawn` (`n` 200, `at`) | riders on `SkiFixtureCarrier` carriers, a prefab that is missing at the next load. See "Custody riders" |
| `prefabalias` | `list` (absolute path of `tools/shipped-prefabs.json`), optional `dry` (default true); or `action: "status"` | T228: maps each dev-made id PrefabID(type, name, Hash128(cid)) onto the loaded pack prefab in PrefabSystem.m_PrefabIndices (reflection). Run at the main menu BEFORE the load, ImportedData parked; save the city under a NEW name and the new file needs no alias. Gone when the game exits. See `docs/research/round2-2026-11-16/tourism-lab/part1/README.md` (main checkout) |
| `playset` | `action`: `list`, `active`, `activate` (`name` or `id`), `clone` (`from`, `name`), `create` (`name`), `enable` (`modId`, `enable`), `status` | T221: playsets through the game's own Paradox SDK (PlatformManager -> PdxSdkPlatform.m_SDKContext -> Mods, decompile 1.6.4f1-pdxsdk). Async: the op returns `running`, `action:status` returns the result; `tools/playset.ps1` wraps both. `create` / `clone` / `enable` only for a playset named "SRM Test ..." (an existing one is reused); no delete, no rename, never the owner's playsets. `activate` switches the active playset: restart the game after it. `activate` and `enable` are refused anywhere but the main menu (T293) |
| `tourism` | `action`: `snapshot` (default), `start` (`every` frames, default 2048), `read` (`from`), `stop`, `bonus` (`pct`, prototype builds only) | read-only tourism numbers: city A, A0 (logistic), the Attractiveness modifier, our share of the attraction sum, vanilla target with and without us, tourist households / people / arrivals, hotel rooms (merged lodges listed), the ledger, whether Tourism Overhaul replaced the vanilla spawner. Read the spawner state after the sim has run: TO disables it about 30 s in |
| `livemap` | `action` on / refill / ptr / read / off, `size` (512), `phase` (0) | Wave 4 dev spike for the trail map texture (research TRAILMAP-TERRAIN-RESEARCH section 4): `on` makes the Texture2D `SkiResortTrailMap`, fills a test pattern (red square = top left) and answers `live://skiresorttrailmap/SkiResortTrailMap` (the path form: the name comes from the path) through `UserImagesManager.AllocateUserImageData`; `refill` repaints it (does the image change without a new URL?), `ptr` calls `UpdateNativePtr`, `read` returns the counters and the last requested name and size, `off` undoes all. Show it with `node tools/testbridge/cdp-eval.mjs --page gameui --await --file tools/testbridge/live-map-img.js`. Off by default, no change to the mod. Header of `TestBridgeSystem.LiveMap.cs` |
| `labels` | | r48: the ground labels without a screenshot. `SkiRunLabelSystem`: `LastDrawn`, `LastNarrow` (trail names hidden last frame because the trail is too narrow on screen for the name) and `state`; `ResortPlanLabelSystem`: `LastDrawn` and `state`. The first label build also writes one Mod.log line with the label and outline render queues. Read-only (`TestBridgeSystem.Labels.cs`) |
| `denyNames` | `names` (rider names), `texts` (other visible text), optional `extra` (more deny names for this call) | r48: every word of `names` and `texts` against the local deny list `%LOCALAPPDATA%\SkiTestBridge\deny-names.txt` plus `extra`, case-insensitive. Replies `pass`, `riders`, `flaggedRiders` / `flaggedTexts` (`name` or `text`, `word`), `denyWords` (a count, never the list), `listFound`, `why`. No deny word at all: `pass` false. Use it through `__denyCheck` (see "Names in a photo"). Read-only (`TestBridgeSystem.DenyNames.cs`) |
| `outfits` | optional `detail` (true) | The winter outfits of our skiers (`TestBridgeSystem.Outfits.cs`, SkiRiderSystem.DevOutfitRead). `tables`: per human prefab its winter set (`blockStart`, `size`, `warm`, `rejected`, `noWarmTop`, `noLongLegs`, `totalWeight`, `ready` (ski-ready characters: a hat, no suit trousers or shoes), `usesReady` (at least 5: riders wear only those); with `detail` every character's `meshes`, `overlays`, `verdict`, `why`, `weight`, `ready`). `dress`: this load's counters (`reseeded`, `coldOnly`, `kept`, `noWarm`, `noSeed`, `noTable`, `offSeason`, `skipped`, `atBoard`, `atAdoption`). `riders`: our riders and skiers now (`total`, `human`, `inSeason`, `cold`, `warmPick`, `coldShare`, `warmShare`, `dressedPick`, `dressedShare` (the pick the rule wants: ski-ready on a ski-ready table), `drawn`, `drawnMatch`, `drawnMismatch`) and up to 10 `mismatches` (vanilla's drawn character differs from the rule's prediction) |
| `seq` | `steps` | starts a sequence |
| `seqStatus` | | `done`, `step`, `error`, `results` |
| `abort` | | stops the sequence and releases all held input |

Component names may be short when they match one type (`SkiRun`), else full (`Game.Objects.Transform`). An ambiguous name returns the
candidates. `dump` leaves out `Deleted` entities unless `none` is given. Pass `none: []` to include them.

### Trigger guard (r48)

A mod trigger called with a missing or wrong-typed argument kills the game. r45: `engine.trigger("skiResort.focusLift", <one entity>)`
ended the process with UI.log "V8 fatal error: Empty MaybeLocal" (exit 0x80000003). focusLift is `TriggerBinding<Entity, Entity>`.
Colossal.UI.Binding's `TriggerBinding<T1, T2>.Callback` reads each argument with a native cohtml call (`JsonReader.Read*` ->
`cohtmlNative.Read*(binder)`, decompiled with ilspycmd at 1.7.0f1). Its try / catch sees managed exceptions only, so the mod cannot
catch this in C#.

`helpers.js` therefore wraps `engine.trigger` in the page when it is injected. A call to a trigger in its table with the wrong
argument count, or a value that does not fit the C# type (Entity = `{index, version}` integers, int, float, bool, string), throws in
the page with a clear message and never reaches the game. Vanilla triggers pass unchecked. A `skiResort.*` name that is not in the
table passes and counts in `__trigGuard.unknown` (no binding reads it). `__trigGuard` holds `armed`, `refused`, `unknown` and
`last`. `__trig(name, ...args)` is the same check as a plain call. Inject `helpers.js` before the first trigger of a session.

The table is generated from the C# registrations (`new TriggerBinding<...>(Group, "name", ...)` in mod/SkiResortMod):

```powershell
node tools/testbridge/trigger-table.mjs --write       # after a trigger is added, removed or retyped
node tools/testbridge/trigger-table.mjs --check       # CI and preflight TRIGGERS: exit 1 when the table is stale
node tools/testbridge/trigger-table.mjs --self-test   # the guard against fake triggers, and a planted stale table
```

The UI bundle's own trigger calls match the C# arity by check-bundle rule R1, so the guard does not refuse them.

### Names in a photo (r48)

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

### Save and load

**Unlock dialogs after a load (2026-11-16).** The first load of a vanilla or older save in a playset queues dozens of "New Signature Building
Available" panels (45 in Royston). Each one pauses the simulation (TimeUISystem forced pause) until its OK is pressed, so a test sees speed 0 and
no frames. DOM mouse events and real clicks do not dismiss them; the button's React `onClick` prop does. `__dclearPopups()` (helpers.js)
presses OK until none is left and replies "popups cleared: N". `tools/loadcheck.ps1` and `sheet.mjs` (step `load`) call it after every load and log
the count; call it yourself after a `__dload` of your own. Never use native input for this.
Gap (2026-11-22, Gloucester, Tourism Overhaul playset): popups that showed DURING the run (signature building unlocks and the
city's next-level milestone) paused the sim at speed 8, and `__dclearPopups()` called later replied "popups cleared: 0". The
owner closed them by hand. A soak must check `sim` speed between readings; the helper needs the milestone panel's button.

**The Load Game list is virtualized (T205).** About 20 rows exist in the DOM; `__dfindSave(name)` scrolls the list until the row shows.
`__dload` uses it. A staged copy lists only with its own `.cid`, and not at all while a byte-identical save is already listed
(loadcheck then loads that save by its own name). The game escapes `.` in a save's file name as `%2E`.

Use the pause menu with real clicks.

To save:

1. Press Esc.
2. Click Save Game.
3. Click the name field.
4. Press `ctrl+a`.
5. Type the name, one `key` step per letter.
6. Click Save.

Then to load:

1. Click Load Game.
2. Click the save.
3. Click Load Game.
4. Click Yes.

**Without window focus (T224):** `__dload(name)`, `__dsave(name)` and `__dexit()` (helpers.js) do the same menu paths with DOM mouse
events on the page elements instead of OS input, so the game window can sit behind other windows and nobody's mouse is taken.
`tools/loadcheck.ps1` uses them. The pause menu opens from the Gear button of the top-right group; `pause-menu-toggle` is the
Advisor button, not the pause menu.
A Steam dialog over the game (seen: a Steam Cloud IOException on a save) can leave the pause screen active with nothing drawn.
`__dpause` then reads `game.activeScreen` 10 without the menu buttons and calls `game.setActiveScreen` 0, then 10, which draws the
menu again (`__dpauseRedraw`, reply "blank pause menu redrawn"). `__dload` and `__dsave` go through `__dpause`.

- `__dload(name)` answers the load dialogs until the bridge counts a new load (`status.preloads`), then replies
  `loading <name> yes <0|1> missing <n> started 1`, or `no save <name>` when the game does not list the file (see "A save copied into
  Saves" below). No load within 60 s throws `LOAD DID NOT START`. The reply says that a load started, not which city arrived:
  `wait-ready.ps1 -Load -Expect <name>` checks the game's `lastSaveName` (exit 3 on a mismatch).
- **Use `load-save.ps1 -Name <save>`** from a shell: it runs `__dload`, waits for READY, verifies the save and injects the helpers
  again. Then it turns the game's autosave off (bridge op `autosave`; a load turns it back on, and each autosave prunes older ones
  past the autosave count). `-KeepAutoSave` leaves it on. Exit 4 = loaded, but autosave is still on. A second load in one session once returned without loading and the test measured the previous city (2026-12-03).
- `__dsave(name)` opens the save panel and gives the name to the panel's own save call (a typed name does not reach the game). It
  replies `saved <name> ...` only after the game's `lastSaveName` reads that name, else `not saved: ...`. It stops without clicking when
  an overwrite `Yes` shows (use a new name).
- `__dexit(seconds)` works from a city, the main menu and the Editor. Outside a city, or when a menu step fails, it calls
  `app.exitApplication` at once. A timer (default 20 s) calls it too if the game is still up. At the main menu never click "Exit"
  yourself (it asks "Are you sure you want to quit?"); `__dexit` quits past that question, also when it is already open.

`__save` / `__saveFromPanel` (helpers.js) write to the local `Saves` folder. They set the target to `Local` with `saveTarget`,
and they restore the player's own target after the click. A save in Steam Cloud could not be read back after a direct launch
(IOException in `SteamCloudStream.LoadCache`, 2026-11-06), so bridge saves stay local.

`__save` is for a new name only. With a name that already exists the typed name did not reach the game, and the Save
button wrote the city's default name as a new file, twice (2026-11-10). To overwrite a bridge save, click its row in the
save panel, then "Overwrite Save", then "Yes"; or use the next free name.

Remove warning icons with care: `Game.Common.Deleted` on every `Game.Notifications.Icon` of a city (58 icons, traffic and
workplace icons among them) while the sim ran at speed 8 was followed by a silent game exit within seconds (2026-11-10; no
dump, no log line, cause not proven). Pause the sim, delete only the few station icons in frame, wait 60 frames, read
`status`. In Photo Mode, `photoMode.setOverlayHidden` hides the icons and deletes nothing.

**A save copied into Saves** (T205): the game lists a save by its `.cid` (the 32 hex characters of its asset id) beside the `.cok`. A
copy made without one was not listed, even after a restart, and a copy with the original's `.cid` would duplicate its asset id. So stage
the copy with a FRESH id, with the game closed: `tools\loadcheck.ps1 -StageOnly` (copies the baseline as `loadcheck_<stem>.cok` and
writes a new `.cid`). UNVERIFIED in game: the game's AssetDatabase source is not in the decompile.

Do not call `engine.trigger("menu.saveGame", name)` by hand. If the save panel is not open, the preview texture is null. Then the game
throws a `NullReferenceException` and shows its error dialog (measured, see `MenuUISystem.cs:896-902` and `GameManager.cs:947`).
`__dsave` calls it only with the panel open.

### Test saves (r222)

A game check first saves the loaded test city as a named bridge save (for the Corwen city: `bridgeCorwenBase`, a `bridge[A-Za-z0-9_-]*` name, see
`__dsave` and `saveat`) and later loads only that save. The game's autosave rotation deletes old autosaves: r220 lost two test autosaves
(09-00-25 and r217's 18-33-41) that way. The rotation prunes autosaves; a named bridge save is outside it (the rotation source is UNVERIFIED, the older bridge saves have stayed). Make the copy before any test edit, and check the save lists in
Load Game (`__dload` replies `no save <name>` when it does not).

### Save at an instant (T327)

`__dsave` takes seconds of menu clicks and the sim runs on meanwhile, so it cannot save "while 2 skiers are mid-transfer-glide" (T317 step 5,
WAVE5-MERGE finding 2). The `saveat` op polls from OnUpdate and calls `GameManager.Save` (the call the pause menu makes) in the frame the
condition holds, with the sim stopped first. Slot recipe:

1. Seat the day riders (`rider dayline`), run at 1x. `{op:"saveat",action:"start",name:"bridgeT317glide",transferring:2}` replies `waiting`.
2. Poll `{op:"saveat",action:"status"}` until `phase` is `done` (`failed` and `timeout` carry `error` / `best`). `transferringAtTrigger` is the
   number the save holds (T317 step 5 expects `transferAdopted` to equal it after the load). The sim stays paused until the save ends,
   then the speed comes back (`resume:false` keeps it paused).
3. `load-save.ps1 -Name bridgeT317glide`, then `skier read` and compare `transferAdopted` with `transferringAtTrigger`.

Only `bridge[A-Za-z0-9_-]*` names are accepted; a bridge save of the same name is replaced. UNVERIFIED in game: that the call works outside the
pause menu (the preview target is made by the op) and that the file lists in Load Game without a restart. If the list misses it, stage the
load with `__dload` after one visit to the Load Game panel.

### Helpers after a load (T327)

Page helpers (`window.__...`) live in the UI page. A load that reloads the page drops them: the wave-5 slot found `__doze` undefined after a
`LoadRo`. By design `load-save.ps1` injected only `helpers.js`; `build-helpers.js` (`__doze`, `__net`, `__put`, `__hubB`, `__track`) and
the other files are separate. Since T327 `load-save.ps1` injects `helpers.js` plus `-Extra` (default `build-helpers.js`, `power-helpers.js`,
`planner-helpers.js`; `pm-helpers.js` only on request, it subscribes to Placemaker events) before the load and again after it. A slot that
loads another way (`__dload` by hand, `sheet.mjs`, `loadcheck.ps1`) re-injects itself:
`node tools/testbridge/bridge-call.mjs --inject tools/testbridge/build-helpers.js --force` (`--force` evaluates even when `window.__st` exists).

### Replay a field map (r17)

A field slot that sees a wrong trail map (labels on labels, a disc under a name) dumps the live payload, and the browser harness replays it:

1. In game, open the hub's trail map (Plan or Panorama) on the area, then
   `{op: "trailMap", action: "dump", dir: "<repo>\\docs\\research\\field\\<date>", name: "slot12-plan-1080"}`. The reply names the file.
2. Copy the file into `mod/SkiResortUI/harness/dumps/` (git-ignored), serve the harness (`node mod/SkiResortUI/harness/serve.js`), and
   open `http://localhost:5173/harness/?mapDump=dumps/slot12-plan-1080.json`. The page loads the scenario "Trail map open, Ash Flat (runs,
   lifts, problems)" and sets `trailMap` to the file's payload: the game's labels, discs and key rows at the harness's text scale. The live
   relief and panorama images do not exist in the browser: the replay shows the Plan view on the cells (`relief` and `pano` cleared, `view` 0).
3. Pick the text scale in the harness and compare with the field shot. A layout rule fix is checked the same way (`npm run build` first).

### The Resort Planner Build / fee / Undo (T327, `planner-helpers.js`)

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

### Wait for ready

After a launch, a save load or a "return to menu", make no bridge or `game_eval` call until the bridge logs READY:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\testbridge\wait-ready.ps1
```

After a save load, pass `-Load -Since <time taken just before the load click>`: READY then counts only after a `MODE` line, so the READY
that follows a save does not pass for a load. The script reads only `SkiTestBridge.log` and sends nothing to the game, with one
exception: with `-Load`, until the log shows that the load started (`PRELOAD`, `MODE` or a `Loading` state), it calls `__danswerLoad()`
every 3 s to answer a late load dialog. Exit 0 = ready, 1 = timeout (with `-Load` also: no load started), 2 = the game is not running
or exited.

READY (in the log, in `status.ready` and in the `ready` op) means every part below has held for 15 s with nothing changing:

- `GameManager.state` is WorldReady, and the mode is MainMenu, Game or Editor.
- The mod manager is initialized and Paradox Mods is registered. The code-mod, loaded and enabled counts stay the same.
- Virtual texturing has no materials left to load and no duplicates to process.
- No TaskManager task is running and no `SaveLoadGame` job is queued (a `Ping` job comes and goes all the time and is ignored).
- The UI view takes bindings, and no page load has finished in the last 15 s.
- The prefab count stays the same.

While the gate is closed, the log gets a WAITING line every 30 s that names what holds it.

Why: with `--uiDeveloperMode`, Gameface live reload is on (`UIManager` `liveReload = developerMode`) unless the FallbackSettings section
below turns it off (`tools/start-game.ps1` sets it before every start since r58). About 6 to 10 s after every
mode change, a "media" reload in `UILiveReload` (`Reloading media 0` in UI.log) loads `reload.html` and then `index.html` again,
so every page helper is lost. The 2026-11-08 silent exits (access violation 0xc0000005 at `cohtml_Unity3DPlugin.dll+0xc410`, no
crash dialog) each came within that window: two UI.logs end on the `Reloading media 0` line, and a third ends in the middle of a page
load. The cause is UNVERIFIED. It is a correlation, not a proof, and READY does not prove that a call is safe.

Measured on 2026-11-08 (83-mod playset, 4K): READY came 45.5 s after the main menu and 40.6 s after a save load. That is close
to the old "main menu + 40 s" rule, which was too short after the menu. None of the 4 launches in that pass had an exit, but
only the last one had the finished gate.

### After any game exit: read the exit code (R15)

A silent exit leaves no WER event, no dump and no log line, but Steam logs the exit code of every game process. **After any exit you did
not cause, read it before you write a word about the cause:**

```powershell
node tools\testbridge\game-exit.mjs --pid <the PID of the process that died> --wait 20
```

It prints one `GAME-EXIT` line from `C:\Program Files (x86)\Steam\logs\gameprocess_log.txt` (Steam writes it 2-10 s after the
exit). With `--pid`, only a line after Steam's last `adding PID <pid>` line counts: Windows reuses PIDs, so an older process can
have an exit line with the same PID. Exit code of the script: 0 quit (code 0), 3 **native fault** (any 0xC0000000 code; 0xC0000005 = access violation, shown with
`!!!`), 4 killed (-1), 5 another code, 1 no line found. A fault means a crash inside the game process: not a kill, not a quit, not
the bridge. Archive Player-prev.log, Mod.log and UI.log at once, before the relaunch rotates them. The tools call it for you:
`wait-ready.ps1` prints the line when the game exited while it waited, `bridge-call.mjs` adds `gameExit` to the reply when the debug
port does not answer, and `sheet.mjs` / `soak.mjs` print the line and put it in the report summary when a new exit line appears
during the run (a sheet that saw a fault exits 3). The line describes the newest exit of the game: it is the cause only when that
process is the one you were using.

### Turning live reload off

**Bridge runs keep live reload OFF.** `tools/start-game.ps1` runs `live-reload.ps1 -Off` before every start (r58; `-LiveReload` skips it).
It is not a machine state: on 2026-12-09 a bridge run started with live reload ON, because a session that snapshots and restores the
.coc files had put back a FallbackSettings.coc without the section. By hand, with the game closed:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\testbridge\live-reload.ps1 -Status   # or -Off / -On
```

`-Off` adds this section to `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\FallbackSettings.coc`, after a
backup beside it (`FallbackSettings.coc.live-reload-<time>.bak`). Only the section changes: every other byte stays, so `-Off` then
`-On` gives the file back. The script refuses to edit while Cities2 runs (exit 2).

```
UIManager Settings
{
    "liveReload": false
}
```

`UIManager` reads it through `AssetDatabase.global.LoadSettings("UIManager Settings", ...)` after its defaults (UIManager.cs:191). With
it, a launch and a save load had 0 page loads and no `Reloading media` line, and the page helpers survived the save load. READY came
43.2 s after the main menu (virtual texturing and prefabs settling) and 20.5 s after a save load (2026-11-08). **The game keeps the
section** when it rewrites the .coc files on exit (measured in round 622, icons2-pass), so it stays off across launches until something
puts an older file back (a .coc restore after a session does; start-game.ps1 sets it again at the next start). Turn it on (`-On`) only to see a UI file edit in a running game; deploys happen with the game closed anyway.
UNVERIFIED: whether this prevents the silent exits (0 exits in the launches since, too few to tell).

### The inline-text probe

`__probeTip(ms = 2000)` (helpers.js) is the round 622 tooltip probe as one call. Hover the row with a real `move`, then await it while the
tooltip shows. It returns the body text (U+00A0 as "⍽", icons as "[file]"), `leadHits` (a run after an inline element that starts
with an ASCII space), `glued` (a word touching an icon), `lines` (what starts each drawn line of a cohinline paragraph), `unitSplits`
(a number and its unit with an ASCII space), `keyRows` (scrollWidth / clientWidth of each icon key row), `inViewport`, the font sizes
and the mutation count over `ms`. `ok` is true when all of these are clean.

`game_eval` returns `{}` for a promise. So start the probe with `__probeTip().then(x => window.__p = x)`, return, and read
`window.__p` in a later call. Wait at least 40 frames after the `move`. A probe that starts while the balloon still settles can count one
mutation; run it again on the same open tooltip. Gameface rejects `:scope` in a selector, so the probe filters `children` instead.

### Practical limits, all measured

- **No bridge or `game_eval` call before READY** (see Wait for ready).
- **The pause menu's exit is two steps** (1.6.4f1): "Exit", then "Exit To Desktop" in the dialog (`__exitToDesktop`).
- **`game_eval` times out after 15 seconds.** Longer work keeps running in the page, but its result is lost. So start the work,
  return, and poll. Loading a small city took about 3 s.
- **DOM rects are client pixels here** (3840 x 2160 at `devicePixelRatio` 1), so `getBoundingClientRect()` gives the click point for a
  real `move`. `innerText` is empty in this UI. Read `textContent` of leaf elements.
- **Hub rows move as the hub's contents change.** Read the rect in the same call as the click. Do not reuse an old rect.
- **Esc goes one level.** It steps back in a tool, cancels a dialog, and opens the pause menu when nothing is left. Bulldozing a
  building shows a Yes / No dialog, and Esc answers No.
- **The selection panel stays closed while a toolbar menu is open.** The `tool` op with no prefab leaves the asset menu showing. A click on a building then opens nothing, and `__relBtn` finds nothing. Press Esc once first.
- **`comp` with `updated` runs too late to matter.** Commands run in UIUpdate, after the Modification phases. `PrepareCleanUpSystem` removes the tag at the end of that frame, so no Modification system sees it (`SystemOrder.cs:50-54`). For this reason, `offgrid` runs in Modification1.
- **Rotate a placement by right-dragging.** Do these steps:
  1. `down` right.
  2. `move` 250 pixels in x (half a turn, `ObjectToolSystem.cs:3554`).
  3. `up`.
  4. `move` back.
  5. `click`.
- **The object tool's raycast is offset by the object's height** (`ObjectToolSystem.cs:3190`), so `hover.hit` lands up to a few meters
  short of the target with the camera tilted, and the object lands there. Read the placed `Transform` for the true position.
- **A station buried or floating:** use Move It, Toolbox, "To Terrain Height", with no terrain edit. If the station sits past a crest, move it along its line first. A large Level brush cuts shelves. When terrain must change, brush 1 to 10 at 35 %, with the target from `engine.trigger("tool.setBrushHeight", worldY - seaLevel)`.
- **`pm` op, lighting:** "Time of Day" changes the sky, not the lamps. The lamps follow sim time (on by about 20:20). Snow gun plumes do not depend on the hour: they run when the calendar is in the gun season (normalized date 0.75 to 1.25), the run's pack is below 0.91 m and it is cold (measured 2026-11-10: 0 of 44 guns at date 0.474 with 102 cm, 37 of 44 at noon at date 0.868 after a melt). Lifts stop outside open hours. A lift with no power stops soon after it is built. To sample chair motion, pick a powered lift at sim day.
- **Close shots:** the camera keeps about 8.5 m above the terrain at any zoom, so a pivot near the ground needs tilt 40 to 60
  to stay on screen. Read `project` for the pivot at a few tilts. Keep the one nearest the screen center. The station roofs hide
  their loading areas from above.
- **Summer shots:** deep snow at 1.4 km and above does not melt in hours at 24 C. Ground below about 800 m goes bare in minutes at x8.
- Alt+F1 reaches the NVIDIA overlay. Files appear in `%USERPROFILE%\Videos\NVIDIA\Cities  Skylines II\` (two spaces), and
  `tools\jxr2png.ps1 -Path <file> -Auto -OutDir <dir>` converts a 4K shot in about 4 s.

This helper is worth defining at the start of a session. It survives until the UI view reloads:

```js
window.__st = (seq) => engine.call("skitest.cmd", JSON.stringify(seq)).then(() => new Promise(r => {
  const t0 = Date.now();
  const poll = () => engine.call("skitest.cmd", JSON.stringify({ op: "seqStatus" })).then(s => {
    const j = JSON.parse(s);
    if (j.done || Date.now() - t0 > 13000) r(s); else setTimeout(poll, 100);
  });
  poll();
}));
```

### Sequence steps

Input steps wait `after` frames afterward (default 2).

| Step | Arguments |
|---|---|
| `move` | `x`, `y` (client pixels, origin top left) or `wx`, `wz`, optional `wy`. `frames` spreads it over frames, for a drag |
| `down`, `up` | `button`: `left` (default), `right`, `middle` |
| `click` | `button`, `hold` frames (default 3) |
| `key` | `keys` such as `"ctrl+shift+l"`, `"enter"`, `"alt+f1"`. `hold` frames (default 3) |
| `keydown`, `keyup` | `key` |
| `wheel` | `delta` (120 is one notch) |
| `wait` | `frames` |
| `camera` | same as the op |
| `settle` | waits for the camera to hold still. `timeout` frames (default 600) |
| `waitFor` | a `dump` query plus `min` (default 1). After `timeout` frames (default 1200), the sequence fails |
| `hover`, `status`, `dump` | adds the reading to `results` |
| `glide` | `x`, `y` or `wx`, `wz`, optional `wy`; `seconds` (default 1), `ease` (default `inOut`). The cursor travels there in real time, eased. A world target is projected again on every frame |
| `campath` | same as the op. The sequence goes on when the move ends. `after` frames (default 0). The reply (frames, seconds, fps, `maxFrameMs`, `hitches` = frames over 25 ms) goes to `results` |
| `ui` | same as the op |
| `sim`, `time`, `money`, `climate`, `tool`, `unlock`, `milestone`, `demand`, `errors`, `pm`, `wind`, `fps`, `overlay`, `terrain` | same as the ops. The reply goes to `results` |

Rectangles in the area tool: the vanilla right-angle snap can pull the closing click off the first corner, so the area stays open and nothing is built (`Area.m_Flags` without `Complete`, a fifth node 0.5 m from the first). Draw test areas slightly off square.

Two guards fail a sequence instead of letting it click on blindly:

- **A new game error stops it**, since an error dialog would swallow the input. Pass `stopOnError: false` on the `seq` when a known
  error is expected, then read `errors`.
- **A press aimed at a world point fails if UI is under the cursor.** Pass `allowUI: true` on the `click` or `down` to allow it.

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

Measured on 2026-11-10 at the Summit Express (a detachable quad chair, tilt from plumb sampled for 6 s): with the save's own wind
(strength 0.23) the chair swung over 2.1 degrees across the line and 5.0 degrees along it. After `{op:"wind",x:0.5,y:0.5,force:true}`
the map read 0.71 within 11 s, and the chair leaned 2.5 degrees with a swing of 2.4 degrees across and 6.2 degrees along. The forced
wind fell to 0.70 in the next 8 s.

## Editor import

Launch with `--startEditor`. The first port 9444 reply comes before the Editor is ready, so wait for "Workspace" in the UI. `helpers.js` has `__rows` and `__enter` for the file browser. The controls:

- Toolbar icon: opens the importer. Click it by its image, not by a coordinate: the `button` whose `img` src matches
  `AssetImport.svg` (at 1660,1912, 112 x 112 in December 2026; the old 1647,1968 misses). In the Gameface UI,
  `document.body.innerText` is undefined, so wait for that button instead of the "Workspace" text.
- The playset can only switch at the main menu. For an ASSET-world import, start in game mode with
  `start-game.ps1 -Playset 'SRM Test Asset Base'`, quit, then start with `-Editor`. A `-Playset` together with `-Editor` is refused.
- Project root button (3300,134).
- Assets folder button (3300,220).
- Back arrow (2947,217).
- `Select Directory`: find it with `__find`.
- Import (3370,1992).

Set Project root to the letter folder. Set Assets folder to the asset folder itself, so the file list shows only that asset. Never point at a letter folder that holds other assets. Result: `ImportedData\c030ee3ff256df91\<Name>\`, log `Logs\AssetPipeline.log`.

## Packaging the release .cok

The op `package` replaces the hand selection of 189 prefabs in the Editor's package panel (docs/RELEASE-CHECKLIST.md section 7, step 2a).
It fills the game's own `DependencyCollector` with the prefabs of `tools/shipped-prefabs.json` and calls the same
`PackageHelper.CreatePackage` as the panel's Create Package button (decompile 1.6.4f1 `Game.UI.Editor/PackagePanelSystem.cs:216-222`,
`PackageHelper.cs:25-121`). It never uploads: no Editor upload, no Paradox Mods call. The upload stays the owner's `dotnet publish`.

- **Render audit** (slot 15, 2026-12-08): the game's collector skips the Geometry and Surfaces of a `RenderPrefab` subclass (`NetPiecePrefab`:
  private base fields are invisible to its `GetFields`). The op checks every RenderPrefab of the closure, adds each mesh / surface the closure
  lacks as an extra root, and replies `renderPrefabs`, `renderRefs`, `renderRefsAdded` (+ sample) and `renderRefsUnresolved`. A real run is
  refused while `renderRefsUnresolved` is not empty. A reference into the game's own database (vanilla: the still rope meshes' cable
  geometry and the Powerline Cables surface) ships with the game and is never added; the reply counts it as `renderRefsVanilla` (+ sample)
  (slot 15b: without this rule the audit pulled three vanilla assets into the closure). Then run `node tools/check-cok.js` on the result: RENDER must be 0.
- **Dry** (the default, any game mode) writes nothing. It resolves each list entry by its frozen content id in the user database
  (ImportedData), then by name, and replies with `found`, `missing`, `cidMismatch` (resolved by name only), the closure the package
  would hold (`assets`, `mb` of the source files, `byType`, `byDatabase`, the 10 biggest), `extraPrefabsInClosure` (prefabs pulled in
  as dependencies that are not on the list), `modDependencies` and `dlcDependencies` (both must be empty) and the user prefabs left out.
- **Real** (`dry: false`) needs the Editor (`--startEditor`). It refuses when anything is missing, a content id differs, or the closure has a
  mod or DLC dependency. It replies at once with `started`. The resave and the virtual-texturing conversion then block frames for a while:
  poll `{op: "package", status: true}` until `state` is `done` (`path`, `mb`) or `failed` (`error`, and `Logs\Editor.log`).
  The bridge log also gets a `package: done` line.
- `name` names the package and the `.cok` (the release uses `ModularSkiResort`). The op hands it to the game's private
  `PackageHelper.BuildPackage`, which uses it only for the staging folder, the backup folder and `AssetDatabase.packages.AddAsset`
  (`PackageHelper.cs:80, 83, 109`). Nothing is renamed on disk afterward. Without `name`, the op calls the public `CreatePackage`, and the
  package takes the main asset's name as in the Editor (`main`, default the first list entry, `PackageHelper.cs:38`). The output is
  `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\.packages\<name>.cok`, next to the game's `.<name>_Backup` folder
  (a copy of the source files, `PackageHelper.cs:83-85`).
- **Hub Card icons (1.0.2).** No prefab references the `<Name>Card.png` assets, so the closure would drop them. The op resolves every
  `gamedata-mirror/ImportedData/SkiResortIcons/*Card.png.cid` to its `ImageAsset` in the user database (optional `icons`: another folder)
  and adds it as an extra root. The reply has `iconsWanted`, `iconsFound` (in the closure) and `iconsMissing`; a real run is refused when
  one is missing or none was found. `tools/check-cok.js` (ICON lines) checks the finished .cok.
- Each call blocks the game for minutes: a dry run took about 3 to 4 minutes in the Editor (2026-11-12). The CDP call of `game_eval` then times
  out after 15 s, so keep the promise on `window` (`engine.call(...).then(r => window.__pk = r)`) and read `window.__pk` when the game
  responds again.
- Quit the game, then move the `.cok` into `mod/SkiResortMod/Package/` before the next start: a `.cok` left in `.packages` loads as a
  local package beside ImportedData (same content ids). Then follow `mod/SkiResortMod/Package/README.md`.

```js
engine.call("skitest.cmd", JSON.stringify({ op: "package", list: "<repo>\\tools\\shipped-prefabs.json", name: "ModularSkiResort" })).then(r => window.__pk = r)
engine.call("skitest.cmd", JSON.stringify({ op: "package", list: "<repo>\\tools\\shipped-prefabs.json", name: "ModularSkiResort", dry: false })).then(r => window.__pk = r)
engine.call("skitest.cmd", JSON.stringify({ op: "package", status: true }))
```

## Old-save load check

The op `loadcheck` and its runner `tools/loadcheck.ps1` turn the machine-checkable steps of docs/research/field/old-save-checklist.md
into one command (DECISIONS 658). The runner reaches the bridge through `bridge-call.mjs`, a small CDP client on the same port and call
as the gameface MCP's `game_eval` (`node bridge-call.mjs --op <base64 json>`, `--js <base64 expression>`, `--inject helpers.js`; base64
because PowerShell 5.1 strips the quotes of a JSON argument to a native command). Any script can use it.
`--retry <n>` connects again up to n times, 5 s apart, when the debug port does not answer (a busy frame on a huge city can hold it past
the 5 s timeout; two speed switches of a measurement were lost that way). Nothing reached the game before a retry, so it is safe for any op. A
measurement runner passes it for the calls it needs and reads the state back (tools/perf-budget.ps1 sets the sim speed that way).

1. `begin` notes the byte length of Player.log, SceneFlow.log, Modding.log and SkiResortMod.Mod.log, and the game error serial.
2. The load goes through `__dload` (helpers.js), the pause menu by DOM events (no focus needed). Then `wait-ready.ps1 -Load -Since <time of the load>`.
3. `report` starts a state machine that waits on sim frames and never blocks a frame. It waits until the simulation runs (a paused game
   is set to speed 1), scans the logs, takes the census and the billing snapshot, samples carrier motion over `motionFrames`, then runs
   the sim at `speed` until the calendar month turns plus 4,096 frames (or the wall-clock limit), takes the billing snapshot again and
   puts the sim speed back. Poll `status` until `state` is `done` or `failed`; the reply then holds `report`.
4. `census` alone: the counts now, no logs, no motion (the runner uses it before the resave).

The report:

- `logs`: gated hits (`ours`) of `Unknown prefab ID` and `Not serializable type` naming Ski, any `Data size mismatch`, `Serializer type
  mismatch` or `ComponentSerializerException`, `Duplicate prefab ID` naming Ski over the whole session (it is a startup line), exceptions
  whose stack names SkiResortMod, mod log `!!!` / `[ERROR]` lines, and game errors since `begin` naming SkiResortMod. Hits from other code
  are listed with `ours: false` and do not fail. `modLogInfo` lists the load pass, ARMED and History [load] lines.
- `census`: `persisted` (entities per `SaveLayouts.All` row, read from SkiResortMod by reflection, plus `.elements` for each buffer
  type), `buildings`, `netEdges`, `runs` and `objects` (carriers, groomers, the coach) by prefab, `summary`, and `motion` (carriers that
  moved more than 5 cm). Live entities only (no `Deleted`, no `Temp`).
- `census.custody` (1.1 skiers): `riders` and `ridersByKind` (`chair`, `gondola`, `tram`, `grip`, `skiCarrier`, `vanillaRide`, `other`:
  creatures whose `CurrentVehicle` is tagged `AmusementRideCart`), `incompleteSeats` (no `Relative` or `RidePassengerAnimation`),
  `engaged` and `orphanedEngaged` (citizens with `EngagedInActivity` and neither `ExpectedRidePassenger` nor a creature on a cart),
  `carts` (our tagged prefabs), `otherCarts` and `markedVehicles` (carrying `SkiCustodyVehicle`; null on a build without it). `logs.vanishedLines` counts mod log lines containing "vanish" since `begin`: the mod
  must log a dropped rider with that word. The runner FAILs (b) and (d) on an orphan or an incomplete seat. Riders are not diffed.
- Vehicles that come and go with the hour (groomers, the coach) are not diffed against the baseline; a difference prints as info.
- `billingBefore` / `billingAfter`: money, our ledger (`SkiGuestCounterSystem.Ledger`: this and last month summed over the signs) and
  every SkiRunBinding as `flags/paid`. `parts.c` fails on a bind charge line, a restore (load pass `restored free` or `[restore]` lines),
  a paid amount that rose or a fresh paid binding: the signature of a lost SkiRunBinding block.

The runner compares the census with the baseline beside the save and judges part (b); parts (a) and (c) come from the op. The JSON
report goes to the main checkout's `docs\research\field\<date>\loadcheck`, also from a worktree; `-OutDir` overrides.

A persisted type with 0 entities fails (b) unless it is newer than the save or the baseline census has 0 too (then info). Part (d)
takes both censuses at sim speed 0: a few running frames change citizens and season passes.

**Which playset (2026-12-02, replaces 2026-11-21).** Every test, release step and baseline save runs on **"MSR Base Test"** (7 mods)
with a near-vanilla city (Corwen: "Corwen - BASE VANILLA TEST 1" or the STARTPOINT content; old-save tests use Corwen saves made
by a release, e.g. `bridger4relcorwendec` from the 1.0.3 pass). "Standard Mod Set" (200+ mods) is the owner's own play set: never
use it for tests, and Ash Flat (built with it) does not load cleanly on MSR Base Test. Switching the playset restarts the game (see the bridge notes below).

**World gate (DECISIONS 664, T228).** The runner first reads `tools\world.ps1 -World Status -Json` and stops (exit 2) unless the world is
a clean PLAYER (published pack, ImportedData parked, playset "MSR Base Test"); `-AnyWorld` runs anyway with the gate off. In a
Player world part (a) also FAILs on any `Unknown prefab ID` line naming a Ski prefab after the load click (a save built outside the
pack: its ids do not resolve) and on a `Duplicate prefab ID` line naming a Ski prefab with an asset other than the pack's own `.cok`.
The pack's own duplicate lines (about 160 per start, asset `pdx_mods/167215_N/ModularSkiResort.cok`) are info. The op reports the exact
counts as `logs.prefabIds` (`unknownSki`, `unknownSkiPreLoad`, `dupSkiPack`, `dupSkiForeign`, `dupSkiForeignPreLoad`, `dupOther`; code in
`TestBridgeSystem.LoadCheck.cs`, in game since the next bridge deploy). A deployed bridge without that field falls back to the capped hit list.
The month detector (T196) follows the mod's own month key (`SkiGuestCounterSystem.Ledger.MonthKey`, since 1bee2e9f); a city with no Welcome
Sign has no such key and the month cannot turn there.

## Perf budget gate

`tools/perf-budget.ps1` measures what the mod costs per simulation step on "SRM Huge City Test Case" at affinity 0x55 (4 cores). It runs
four sittings in one session, in the order mod in, mod out, mod out, mod in (`-Order`). Mod in is the playset "MSR Base Test". Mod out
is the playset "SRM Test MSR Base Test no ski". The game's Performance preference is set to "Simulation speed", so the steps per frame
are pinned (N = 6 at speed 3). Cost per step = mean frame ms / N, mod in minus mod out, over all windows. Each pair (in1 - out1,
in2 - out2) is reported on its own: a large difference between the pairs shows an order or warm-up bias. It FAILs (exit 1) over
`-BudgetMs` (default 2.0; r237 +2.8, r238 +1.9, r239 +1.1). About 45 minutes.

What it refuses (exit 2), before any measurement time where it can:
- Cities2 runs, or `world.ps1 -World Status` is not PLAYER (in another world a dev copy in Mods loads with the no-ski playset too), or
  its playset is not OK or the bridge is off (the run could not put the playset back through the bridge).
- `deploy-check.ps1` with the game closed has a FAIL, or a STALE other than the rows that need a game start (log-stamp, log-time,
  ui-source, bridge-log). After the first start it must read ALL PASS with the same stamp and commit. The result names the build by that
  stamp and commit, not by free text (`-Note` adds a remark).
- A mod set that drifted. The first mod-in sitting is the reference: the code mods the game loaded (Modding.log "Loaded <name>,
  Version="), the UI modules ("Registered UI Module ... from <name>") and the bridge's READY counts. Every in sitting must equal it.
  Every out sitting must equal it minus SkiResortMod (its code mod and its UI module). Asset-only mods show in neither and are not compared.

What it checks in each sitting: autosave off through the bridge, confirmed by the reply (`enabled` false), else the sitting is abandoned
(an autosave of the test city would prune the player's real autosaves). Mod in or out, proven twice: the bridge reply to the
Diagnostics setting ("SkiResortMod.Mod is not loaded" on the out side) and whether SkiResortMod.Mod.log was written after the measured game started (a playset switch first boots the old set, which writes the log too).
A window counts when it ran its length at speed 3 (polled), at 0x55 (read back before and after) and at the pinned N; else it is taken
again. With no valid windows the exit is 3 (no verdict). A background job sets 0x55 on every Cities2 process within 250 ms of its start
(before the job system sizes its workers). Sim speed sets go through `bridge-call --retry` and are read back.

What it puts back: Settings.coc (byte-identical, hash checked), the Diagnostics option (its value before the first in sitting, set back at
the end of each in sitting), and the playset that was active before the run: at the end it reads the active playset from `world.ps1` again and restores the
original when they differ (a start that switched the playset and then failed is covered). It reports any save file (`*.cok`
in the game's Saves folder or the game's Steam Cloud folder) written during the run. Evidence (every reply, the window JSON, the logs of
every sitting, deploy-check output, result.json) goes to `docs/research/field/<date>/perf-budget-<time>/` in the main checkout.
`-SelfTest` checks the restore rule, the mod-set compare, the mod-log proof and the own-game rule on planted cases (no game, no files). The run quits only the Cities2 it started (by PID) and pins only that one to 0x55. When another Cities2 runs (you started one during the run), the run leaves it alone, skips the playset restore and ends with exit 3. Each quit injects helpers.js first (a boot at the main menu has none) and records only an exit line newer than the quit (`<tag>-quit.txt`). Release step:
docs/RELEASE-CHECKLIST.md section 8, step 5.4. The method behind it: docs/research/field/2026-12-18/perf-huge-4core/BISECT.md.

## Custody riders (seat and fixture)

`TestBridgeSystem.Seat.cs` (ported from the skier ride spike). Riders are outdoor walkers first, then residents made for citizens who are
inside a building (`walkers:false` forces those). Vehicles are the riding lift carriers (`chairs`), or invisible tagged objects of a grip
prefab (`anchors`: a line per object; `skis`: one rider each), placed at `at` or at the lowest carrier of each lift. `read` reports the
riders in the world by vehicle prefab, and `vanished` (the game removed the citizen) and `gaps` (a held rider without a tagged vehicle)
since the last load. `release` is a world scan, so it also works on a loaded save. Both ops add `SkiCustodyVehicle` to the vehicle when
the loaded mod has the type (1.0.6 on; reply `marked`).

**Which builds hold these riders:** 1.0.5 (the released pack), main and r7 builds. On r8 custody builds the mod's heal releases marks of
kind 4 / 6 without a host every 4096 sim frames, so riders on `anchors` and `skis` do not stay seated there (the op sets no `m_Host`).
Run the stress tests with anchor or ski riders on a main / r7 build.

Fixture save: `fixture register`, a moment later `fixture spawn`, then save under a `bridge*` name. Restart and load it WITHOUT register:
the log shows `Unknown prefab ID: StaticObjectPrefab:SkiFixtureCarrier`, and the placeholder carriers keep their riders and cart tag
(proven on 1.0.5). loadcheck part (a) FAILs on that line by design.

Perf with riders: `perf-riders.ps1 -Riders 3000 [-GearPrefab <prop>]` measures riders off / on / with gear stand-ins at 1080p and 4K,
sim speeds 1 and 8, and puts the screen size back. `gear` stand-ins do not follow the riders (draw cost only); never save with them.

Probe LQ2: `loadcheck` `{action:"citizens"}` returns 100 citizens as `[index, version, m_PseudoRandom, m_BirthDay]`; sent back as
`rows` after a save and load it counts the entity ids that still name the same citizen. `loadcheck.ps1 -Resave` reports it as info in (d).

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

## Rules of use

- **Measuring without window focus (op `pointer`, 2026-11-20).** When the game window cannot be brought to the front, hold a
  game-side cursor with `pointer` instead of `move`. Frame times of an unfocused window can be throttled: compare A and B in the
  same run and the same state, never against numbers from a focused run.

- **Input needs focus.** Every input step checks that the game is the foreground window. If it is not, the step fails the sequence,
  so input cannot land in another app. First bring the game to the front from outside, with `tools/testbridge/focus-game.ps1` (above).
  Never use `open_application` from computer use: it starts a second game. The game loses focus whenever the Claude desktop app
  comes to the front. Check `status.focused`.
- **A dead corner can swallow clicks.** In a large playset (83 code mods, 2026-11-07), synthetic clicks in the top-right corner
  (x >= ~3200, y < ~350 at 3840 x 2160) never reached the UI. This includes vanilla buttons, so the cause is the environment, not our
  panel. There, dispatch `mousedown`, `mouseup` and `click` MouseEvents on the element through the UI eval instead (Gameface has no
  `Element.click`).
- **Left-hand traffic needs a new city** (a loaded save keeps its own setting). The New Game toggle persists in `UserState.coc`, so
  restore it afterward, with the game closed.
- **It takes the real mouse while a sequence runs.** Nobody else can use the PC during input steps. Reads never touch the mouse.
- Sequences release held buttons and keys when they end, fail or abort.
- To measure performance, use `perf`, never `dump`: `dump` builds a query and reflects on every call. For an A/B, use the same camera
  for both halves, run nothing else heavy, and alternate the halves so city drift averages out.

## Building a city from scratch (citybuilder, 2026-11-15)

Helper files, loaded into the game UI with `node tools/testbridge/cdp-eval.mjs --page gameui --file <file>` after
`helpers.js` (or `bridge-call.mjs --inject <file> --force`; `load-save.ps1` re-injects them after a load, see "Helpers after a load"):

- `cdp-eval.mjs` evaluates JS in one Gameface CDP page chosen by URL substring. The gameface MCP only reaches the game UI
  (`gameui`). The in-game Paradox Mods screen is a second page (`modsui`), and playsets are switched there by MouseEvent dispatch
  (Gameface has no `PointerEvent`). Adding a mod to the active playset freezes the game for up to ~2 minutes while it loads.
- `pm-helpers.js` drives Placemaker (`__pmBuild(recipe, preset, outline)`): about 10 s per zoned grid, the fastest way to a town.
- `build-helpers.js`: `__net` (draw a net), `__put` (place a building), `__doze` (bulldoze with the tooltip Yes), `__hubB` (hub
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

## Crash dumps (ProcDump)

ProcDump (Sysinternals) is at `..\tools\procdump\procdump64.exe` beside the repo (outside it, not tracked). For a bridge session,
start it once the game is READY, in the background: `procdump64 -accepteula -mp -e <Cities2 PID> <dump dir>`. It writes a minidump
with full memory only on an unhandled exception (`-e`). Point the dump dir at the session's field folder `logs\`. A dump is large
(several GB): keep it out of git and delete it after the triage. Origin: r56 had a native 0xC0000005 crash with no stack and no dump.
