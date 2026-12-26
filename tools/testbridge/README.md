# SkiTestBridge: a dev-only helper for driving in-game tests

This is a separate local mod. It is not part of Modular Ski Resort. It never goes into the publish upload (the project refuses
`Publish`). `SkiResortMod.dll` does not change, so a driven test runs the build that ships. Without `--uiDeveloperMode` on the
game's command line, it registers nothing.

It adds what the gameface MCP lacks: real mouse and keyboard input at world positions, camera control and ECS state as JSON.

**This page is enough for a normal run.** The reference is in `ref/`, one file per topic, listed at the end: open the one section you need.

## A normal run

From the repo root. `start-game.ps1` returns at READY and `load-save.ps1` when the named save is proven loaded, so nothing needs a guessed wait.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\deploy-check.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File tools\start-game.ps1 -Label "r260 check" -Playset "MSR Base Test"
powershell -NoProfile -ExecutionPolicy Bypass -File tools\testbridge\load-save.ps1 -Name bridgeCorwenBase
node tools\testbridge\br.mjs now + run 1
node tools\testbridge\br.mjs quit
```

1. `deploy-check.ps1` says whether the game would run what HEAD says. A STALE `bridge` line: rebuild the bridge with the game closed
   (`dotnet build -c Release` in this folder deploys it; `dotnet build -t:Compile` only checks that it compiles).
2. `start-game.ps1` archives the last logs, turns live reload off, starts the game and checks the playset. Always pass `-Playset`.
3. `load-save.ps1` loads through the menu, answers the dialogs, waits for READY, injects the helpers and turns autosave off (each autosave
   deletes an older one of the player's). Load a `bridge...` save or a copy, and save only under a `bridge...` name.
4. `run <speed>` closes popups, brings the game to the front and sets the speed.
5. `quit` leaves through the menu, waits for the process and prints Steam's exit code. Never stop the process.

## br.mjs, the short way to call the bridge

One process, one connection, as many calls as you like, joined by `+`. It puts `helpers.js` into the page when it is missing or older, tries a
silent port again, and prints only what you ask for. `--help` lists the calls.

```powershell
node tools\testbridge\br.mjs sim speed=8 + perf action=start + wait 60 + perf action=read --pick meanMs,p99Ms,simFramesPerSecond
node tools\testbridge\br.mjs read skiResort.resortLive --pick 0.runsOpen,0.liftsClosed,0.seasonHint
node tools\testbridge\br.mjs errors since=79 + popups
node tools\testbridge\br.mjs js "@probe.js" --with planner-helpers.js --out reply.json
```

| Call | Does |
|---|---|
| `now` | one line: date, speed, frame, temperature, money, focus, errors, bridge build |
| `<op> key=value ...` | any op: `transit`, `rider action=day`, `skier action=read`, `perf action=mod`, `time minutes=1440`, `sim speed=0` |
| `city` | the player's overview: money by item, people, jobs, demand with reasons, milestone, problem icons with a place, land |
| `read <group.name>` | one UI binding: `skiResort.lifts`, `.runs`, `.runLive`, `.resorts`, `.resortLive`, `.problems`, `.buildings`, `.city`, `.liftRiders` (the shown area only) |
| `js <script or @file>` | an expression or statements in the page (the last value comes back), promises awaited, up to `--timeout` seconds |
| `watch every=30 "line=Bus 3" depot=Bus "until=Bus3.waiting > 500"` | values by the game clock into a CSV, stops on the condition ([ref/measuring.md](ref/measuring.md)) |
| `newcity`, `newcity map="River Valley" [dry=true]` | in the main menu: the maps, or a new city started as a new player does ([ref/start.md](ref/start.md)) |
| `popups`, `run <speed>`, `focus`, `errors since=<serial>`, `wait <s>`, `quit` | see above |

- `--pick a.b,c.0.d,list.*.name` keeps those paths. A whole `status` is 1.2 KB, `resortLive` 7 KB: pick.
- Look one op up instead of reading the table: `grep "^| .rider." tools/testbridge/ref/ops*.md`.
- In PowerShell 5.1 use `key=value` or `@file`: it strips the quotes of raw JSON.
- Scripts that need the raw reply on one line use `bridge-call.mjs` (base64 arguments). `cdp.mjs` is the connection both share.

## A soak

```powershell
node tools\testbridge\soak-save.mjs --save "<save name>" --through April
```

It copies the save under a bridge name, starts, loads, runs at speed 8, samples every game hour, stops on an error of ours, a crash or a stall, and
writes a CSV and a summary. About 14 to 18 minutes per game month in a big city. [ref/measuring.md](ref/measuring.md)

A repeatable check with pass and fail rows is a sheet: `node tools\testbridge\sheet.mjs <sheet.json>` (examples in `sheets/`).

## What every run trips over

- **The game writes the month as a day of January.** `2029-01-02 11:15` in `status.time` is February 2029, 11:15. A game day is a month:
  262,144 sim frames, 12 to the year. `br now` prints it as `2029-02 11:15`.
- **No call before READY** after a start or a load. The scripts wait for it (`wait-ready.ps1` alone reads only the log).
- **A game that is not in front runs speed 8 at about a quarter of the pace.** Only `tools/testbridge/focus-game.ps1` brings it to the front.
- **Popups hold the simulation**: signature buildings, milestones, the error dialog. The speed reads 0. `br popups`.
- **Errors on screen are often not ours.** A load in the test playset logs about 50 from FindIt. `br errors` marks ours; note the serial after the load.
- **A stall keeps the port silent for seconds.** `br` tries again; `bridge-call.mjs` only with `--retry <n>`.
- **`perf systemCost` can raise an exception in the mod's systems.** Use it on a throwaway city, never in a soak.
- **A trigger with a wrong argument kills the game.** `helpers.js` guards `engine.trigger`; `__trig(name, ...)` is the checked call.
- **One `game_eval` through the MCP ends after 15 seconds and gives `{}` for a promise.** `br js` waits.
- **The game vanished?** `node tools\testbridge\game-exit.mjs --pid <pid> --wait 20` before a word about the cause, then archive the logs.
- **The game lists its saves once, at its start**, and only with an id file. Copy a save with the game closed (`soak-save.mjs` and
  `loadcheck.ps1 -StageOnly` write the id).
- **While `ui hidden:true` holds, no command gets through**: the bridge talks through the game UI, so `br` times out until the seconds are over.
  `photo` hides the UI by itself. Hide it only for a film that OBS records.
- **Real input takes the mouse.** Prefer ops and DOM helpers; screenshot only for what data cannot say. No computer use with the bridge.

## Where the rest is

Older notes cite this README by section name. Each section kept its name:

| File | Sections |
|---|---|
| [ref/start.md](ref/start.md) | Install. Starting the game without the launcher. A new city. Wait for ready. After any game exit: read the exit code. Turning live reload off. Crash dumps |
| [ref/calling.md](ref/calling.md) | Keep tests fast. Trigger guard. Sequence steps. Helpers after a load. The inline-text probe. Practical limits. Rules of use |
| [ref/ops.md](ref/ops.md) | Calling it: every general op with its arguments and reply |
| [ref/ops-ski.md](ref/ops-ski.md) | The ops for our mod (folder `Ski/`), and what it adds to the general ones |
| [ref/saves.md](ref/saves.md) | Save and load (unlock dialogs, without window focus, a save copied into Saves). Test saves. Save at an instant. Old-save load check |
| [ref/filming.md](ref/filming.md) | Names in a photo. Filming: `campath`, `glide`, `ui`, `overlay`, `fps`, `terrain`, Move It, Fitting a building, `wind` |
| [ref/building.md](ref/building.md) | Building a test city. Placing (`__place`, `__net`). A transit line. A subway. Building a city from scratch |
| [ref/our-cities.md](ref/our-cities.md) | The mod and the game's rules. Building a ski area by script. The Resort Planner Build / fee / Undo. Replay a field map |
| [ref/playing.md](ref/playing.md) | How the game works, for testing: the first hour of a new city, time, a citizen's day, leisure, tourists, car or transit, lines and depots, parking, services, jams, zoning and rents, the budget |
| [ref/measuring.md](ref/measuring.md) | Soak of a saved city. Follow values over time. Perf budget gate. Custody riders |
| [ref/release.md](ref/release.md) | Editor import. Packaging the release .cok |

A new fact goes into the file of its topic; this page takes only what every run needs. `test-bridge-scripts.mjs` checks the links, that this page stays
short, and the scripts against a stand-in for the game.
