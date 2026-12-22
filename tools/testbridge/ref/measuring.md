# Measuring

Part of the test bridge's reference (quick start and the list of all sections: [README.md](../README.md)). Here: the soak of a saved city, the perf budget gate, custody riders.

## Soak of a saved city (r260, `soak-save.mjs`)

One command copies a save under a bridge name, starts the game, loads the copy, runs it at speed 8 to a game date, takes one sample per game
hour and stops by itself. `--help` lists the options; `--dry` prints the plan and changes nothing.

```powershell
node tools\testbridge\soak-save.mjs --save "<save name>" --through April
```

- **Time.** 14 minutes per game month at 200,000 people (measured 2026-12-18), so 14 to 18 at 250,000: November to the end of April takes
  about 85 to 110 minutes, a year about 3 to 3.5 hours. A game that is not in front takes about four times as long.
- **Output** (`%TEMP%\ski-soak\<copy>-<time>` or `--out`): `samples.csv`, `samples.jsonl` (every trail, lift and alert), `summary.md` (by month,
  every change with its date, the reasons each lift was closed for, the slowest frames, errors), `soak.log`, `status.json` (now, minutes left).
- **It stops on** an error of our mod (the bridge's `errors` op and `[ERROR]` or `!!!` lines in its log), the end of the process (with Steam's exit
  code), a page that answers nothing for 5 minutes, or a sim that stands for `--stall` seconds after popups were closed and the speed was set
  again. Errors of other mods are listed and do not stop it.
- **The save is only read.** Its hash is compared after the run and the summary says so. The copy stays; delete it in the game's Load Game
  list (Steam Cloud brings back a file that is deleted on disk).
- It watches the hub's values only for about 2 seconds per sample, so the mod's cost is that of a closed hub.
- Run it in the background and read `status.json`; a stopped script leaves the game running, and `--attach --out <same folder>` goes on.
- `soak.mjs` is another tool: one climate frozen at chosen dates (gate G-B).

The scripts are tested against a stand-in for the game: `node tools/testbridge/test-bridge-scripts.mjs` (CI and gates).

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
