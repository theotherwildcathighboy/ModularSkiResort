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

## Follow values over time

`br.mjs watch` looks at values every N minutes on the game clock, writes a CSV row per look and ends with first, last, least, most and mean of each.
Start it in a window of its own (or in the background) while the city runs; other `br` calls work beside it.

```powershell
node tools\testbridge\br.mjs watch every=30 for=2d "line=Subway 1" depot=Subway "until=Subway1.waiting > 800"
node tools\testbridge\br.mjs watch every=10 for=6h out=yard.csv building=12345:6 citizen=98765:4 "until=12345:6.problems = "
node tools\testbridge\br.mjs watch "near: transit near='1200,-340,500' > lines.*.waiting" "fps: perf action=read > fps"
```

- `line=`: `riders`, `waiting`, `active`, `target`. `depot=<type>`: `out`, `free`, `inMaintenance`, `short`. `citizen=`: `purpose`, `stage`, `now`, `target`.
  `building=`: `problems`, `efficiency`. The column is the name without spaces, a dot and the value: `Subway1.waiting`.
- Any other op: `"name: op key='a b' > path"`. A path with `*` adds up numbers and joins words.
- `every` and `for` in minutes, or `6h`, `2d` (defaults 30 and 24 h). `until` may stand several times: one is enough. `>` `>=` `<` `<=` `=` `!=`, `~` = contains.
- It sets no speed. When the clock stands still for a minute it closes the popups, and it gives up after one more minute (`popups=false`: without the second one).
- Exit 0: the condition held, or the time ended without one. 3: the time ended and no condition held. The file holds every row up to a crash.

## Perf budget gate

`tools/perf-budget.ps1` measures what the mod costs per simulation step on "SRM Huge City Test Case" at affinity 0x55 (4 cores), and says
so only when the noise allows it. The game's Performance preference is set to "Simulation speed", so the steps per frame are pinned (N = 6
at speed 3). Cost per step = mean frame ms / N.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\perf-budget.ps1
```

| | `-Method toggle` (default, the gate) | `-Method launch` |
|---|---|---|
| Compares | the mod's systems on and off inside one running game | mod in and mod out (playset "SRM Test MSR Base Test no ski"), one game start each |
| Run | 2 game starts, 2 blocks of 4 windows of 120 s each: on off off on, then off on on off (the second start begins with the other one) | in, out, out, in; 2 windows each, at the same simulation steps after the load |
| One difference | (on + on - off - off) / 2 of a block; a steady drift cancels | k-th in minus k-th out |
| Expected noise (SD of one difference) | 0.40 ms per step | 0.92 (0.65 per game start, times the root of 2) |
| Limit with the default run | 0.79: PASS up to 0.46, FAIL over 1.12 | 2.27: PASS up to 1.20, FAIL over 3.34 |
| Time (estimate) | about 55 minutes | about 50 minutes |
| Does not see | what the mod costs by being there: its prefabs, placed content, UI page, and data its systems already wrote | nothing, but only a very large cost shows |

**The limit comes from the noise.** One margin = 1.645 x SD / root of the number of differences (one-sided 95 %). Limit = baseline + 2 margins,
the baseline being what the released mod is known to cost (`-BaselineMs`, 0.13: its own timed main thread). The verdict:
- **PASS** (exit 0): the cost is at least one margin under the limit.
- **FAIL** (exit 1): the cost is more than one margin over the limit, or the blocks were noisy and it is over the limit even with the noise they showed.
- **No valid measurement** (exit 3, not a verdict): the cost is within one margin of the limit; or the differences spread more than the expected
  noise explains (95 % point, 0.64 for 4 blocks); or the mod reads as a gain far beyond the noise; or a take failed. Run it again on a quiet
  machine. For a cost near the limit use `-Blocks 3`: more blocks give smaller margins and a lower limit.

At the expected noise a build that costs the baseline passes about 9 times in 10 and never fails; one that costs 1.5 ms per step fails about
93 % of the time and 2.0 practically always. Raise the baseline only for a cost that was measured and accepted, never to turn a FAIL into a PASS.

**Why a toggle.** Two starts of the same build on the same save differ by about 0.65 ms per step (SD, up to 1.9 between two), also at the same
simulation steps, so matching windows across starts does not remove it. Windows inside one process differ by 0.40. A pair of starts costs about
25 minutes, a block about 10. Use `-Method launch` when a change adds prefabs, placed content or data rather than systems, and pool several
runs of the same build with `-Replay`.

**Windows start at simulation steps, not at seconds.** The cost per step falls by about 2.5 ms in the first 9,400 steps after a load. The first
window starts after that (`-SettleSteps`, about 6 minutes). After every switch the run waits 45 s, so the mod's catch-up is not in a window.

`-Replay <run folders>` gives the verdict over the result.json of earlier runs, offline, older in / out runs included. Comma-separated folders are
also pooled: pool only runs of one build. `-SelfTest` checks the verdict rule on planted and recorded numbers, the block layout, the restore rule,
the mod-set compare, the mod-log proof and the own-game rule (no game, no files). `-WhatIf` prints the plan and the limits.

What it refuses (exit 2), before any measurement time where it can:
- Cities2 runs, or `world.ps1 -World Status` is not PLAYER (in another world a dev copy in Mods loads with the no-ski playset too), or
  its playset is not OK or the bridge is off (the run could not put the playset back through the bridge).
- The save cannot be copied. The run loads a byte copy (`copy-save.mjs`, made while the game is closed, about 200 MB, kept and used again):
  `bridgePerf-<hash>`, or any `bridge*` save with the same content. The game lists only one of several byte-identical saves. The original is only read, and its hash is compared at the end (`originalSaveUnchanged`).
- `deploy-check.ps1` with the game closed has a FAIL, or a STALE other than the rows that need a game start (log-stamp, log-time,
  ui-source, bridge-log). After the first start it must read ALL PASS with the same stamp and commit. The result names the build by that
  stamp and commit, not by free text (`-Note` adds a remark).
- A mod set that drifted. The first mod-in sitting is the reference: the code mods the game loaded (Modding.log "Loaded <name>,
  Version="), the UI modules ("Registered UI Module ... from <name>") and the bridge's READY counts. Every in sitting must equal it.
  Every out sitting must equal it minus SkiResortMod (its code mod and its UI module). Asset-only mods show in neither and are not compared.

What it checks in each sitting: autosave off through the bridge, confirmed by the reply (`enabled` false), else the sitting is abandoned
(an autosave of the test city would prune the player's real autosaves). Mod in or out, proven twice: the bridge reply to the
Diagnostics setting ("SkiResortMod.Mod is not loaded" on the out side) and whether SkiResortMod.Mod.log was written after the measured game started (a playset switch first boots the old set, which writes the log too).
A window counts when it ran its length at speed 3 (polled), at 0x55 (read back before and after) and at the pinned N, and when the mod's systems
were still in the state asked for (read after the window); else it is taken again. After a switch the reply must show no system on, or exactly
the ones that were on before. With no valid windows the exit is 3 (no verdict). A background job sets 0x55 on every Cities2 process within 250 ms of its start
(before the job system sizes its workers). Sim speed sets go through `bridge-call --retry` and are read back.

What it puts back: Settings.coc (byte-identical, hash checked), the Diagnostics option (its value before the first in sitting, set back at
the end of each in sitting), and the playset that was active before the run: at the end it reads the active playset from `world.ps1` again and restores the
original when they differ (a start that switched the playset and then failed is covered). It reports any save file (`*.cok`
in the game's Saves folder or the game's Steam Cloud folder) written during the run. Evidence (every reply, the window JSON, the logs of
every sitting, deploy-check output, result.json) goes to `docs/research/field/<date>/perf-budget-<time>/` in the main checkout.
The run quits only the Cities2 it started (by PID) and pins only that one to 0x55. When another Cities2 runs (you started one during the run), the run leaves it alone, skips the playset restore and ends with exit 3. Each quit injects helpers.js first (a boot at the main menu has none) and records only an exit line newer than the quit (`<tag>-quit.txt`). Release step:
docs/RELEASE-CHECKLIST.md section 8, step 5.4. The noise figures and the replay of old runs: docs/research/1.2/PERF-GATE.md.

## Custody riders (seat and fixture)

`Ski/TestBridgeSystem.Seat.cs` (ported from the skier ride spike). Riders are outdoor walkers first, then residents made for citizens who are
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

## Trips and traffic of two builds (`trip-compare.mjs`)
What does another mod do to a ski day? Run `sheets/mod-days.json` on the same save once per playset, with another `--var tag=`.
It lets the city settle first: Realistic Workplaces and Tourism Overhaul change homes, jobs and tourists in the first days. It never saves.
Use a copied playset (`SRM Test ...`) with single mods off to find which mod moved a number.

Do more guests arrive, and do they slow the city down? Run `sheets/price-days.json` with each build on the same save, then:

```
node tools\testbridge\trip-compare.mjs --a ref:tappan --b <run>\market-100-day2.json <run>\market-100-start.json <game log>
```

- A side takes readings of op `market`, copies of `SkiResortMod.Mod.log` and the reference days `ref:tappan` and `ref:corwen`, in any mix.
- A log fills in the day of a reading. It is the only source of the hours at stops, and of trip hours for builds before the ski-day part of `market`.
- `--list` shows the days found, `--pick-a` and `--pick-b` take some of them. Several days are added up. Two days say more than one.
- "with A's mix of guests" removes the effect of more guests without a car. They travel the longest, so they lower the share of all guests.
- A verdict needs more than chance: two standard errors and 3 points for shares, 10 % and half an hour for trip hours, 1.5 points for traffic.
- The traffic rows need a bridge with `city.traffic`. The save keeps the traffic numbers, so `market-<price>-start.json` shows the city before the run.
- Compare the same hour of the day. The mod keeps no measured hours per distance, so those rows show what it expects.
