# Saves

Part of the test bridge's reference (quick start and the list of all sections: [README.md](../README.md)). Here: loading, saving, staging a copy, the old-save check.

## Save and load

**Unlock dialogs after a load (2026-11-16).** The first load of a vanilla or older save in a playset queues dozens of "New Signature Building
Available" panels (45 in Royston). Each one pauses the simulation (TimeUISystem forced pause) until its OK is pressed, so a test sees speed 0 and
no frames. DOM mouse events and real clicks do not dismiss them; the button's React `onClick` prop does. `__dclearPopups()` (helpers.js)
presses OK until none is left and replies "popups cleared: N". `tools/loadcheck.ps1` and `sheet.mjs` (step `load`) call it after every load and log
the count; call it yourself after a `__dload` of your own. Never use native input for this.
Popups that show DURING a run (signature building unlocks, the city's next-level milestone, the game's error dialog) pause the sim too.
Their buttons read Close or Continue, which `__dclearPopups()` did not press before r260 (2026-11-22, Gloucester: "popups cleared: 0", the
owner closed them by hand; 2026-12-15: a soak stood for 5 minutes). It now presses OK anywhere, and Close and Continue in the middle of the
screen outside our hub; `__lastPopups` says what it closed. `br.mjs popups` does the same from a shell. UNVERIFIED in game since the change.
A run of your own must still read the sim speed between samples; `soak-save.mjs` does.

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

## Test saves (r222)

A game check first saves the loaded test city as a named bridge save (for the Corwen city: `bridgeCorwenBase`, a `bridge[A-Za-z0-9_-]*` name, see
`__dsave` and `saveat`) and later loads only that save. The game's autosave rotation deletes old autosaves: r220 lost two test autosaves
(09-00-25 and r217's 18-33-41) that way. The rotation prunes autosaves; a named bridge save is outside it (the rotation source is UNVERIFIED, the older bridge saves have stayed). Make the copy before any test edit, and check the save lists in
Load Game (`__dload` replies `no save <name>` when it does not).

## Save at an instant (T327)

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
`Ski/TestBridgeSystem.LoadCheck.cs`, in game since the next bridge deploy). A deployed bridge without that field falls back to the capped hit list.
The month detector (T196) follows the mod's own month key (`SkiGuestCounterSystem.Ledger.MonthKey`, since 1bee2e9f); a city with no Welcome
Sign has no such key and the month cannot turn there.
