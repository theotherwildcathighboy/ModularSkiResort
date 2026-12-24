# Starting, stopping and focus

Part of the test bridge's reference (quick start and the list of all sections: [README.md](../README.md)). Here: install, start-game.ps1, playset, a new city, focus, READY, live reload, exit codes, crash dumps.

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

## Starting the game without the launcher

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

## A new city

In the main menu (READY, no city loaded):

```powershell
node tools\testbridge\br.mjs newcity                                            # the maps: climate, latitude, resources, outside connections
node tools\testbridge\br.mjs newcity map="River Valley" name="Test Town" dry=true   # checks the words and prints the trigger, changes nothing
node tools\testbridge\br.mjs newcity map="River Valley" name="Test Town"            # starts, waits for READY, checks what loaded
```

Without more words the city starts as a new player's: the mode's own starting money, nothing unlocked, the start tiles only, natural
disasters on (they unlock at milestone 4), right-hand traffic, NormalMode, the map's theme. `money`, `unlockall`, `tiles`, `disasters`, `lefthand`
(true / false), `mode` and `theme` change that. `custom=true` lists the player's own maps. Autosave goes off as after `load-save.ps1`
(`autosave=true` keeps it). The next step is [playing.md](playing.md), "The first hour of a new city".

- It sends the New Game screen's own trigger, `menu.newGame {mapId, cityName, theme, options, gameMode}` (MenuUISystem.cs:71-100, :484, :761-795). A
  wrong map id only logs an error there, so the command checks every word against `menu.maps` and `menu.gameModes` first.
- **The game keeps the five switches** as the defaults of the next New Game screen (MenuUISystem.cs:833-866). The command prints which ones it changes.
- **Tutorials go off** (a setting of the game, also printed): while their introduction list is open, no milestone is reached (MilestoneSystem.cs:73), and most
  zones and tools stay locked behind it. `tutorials=true` leaves them on.
- **There is no switch for seasons.** The climate belongs to the map. Every city starts in the year the map names, else this year.
- Which mods run is the playset's matter: "base game plus our mod" is a playset, set before the start (`start-game.ps1 -Playset`).

The maps that come with the game, read from their files (1.7.0f1). No map has an outside water connection, so water cannot be bought, and
all have road, air and electricity. Amounts are millions of the game's units over the **whole** map.

| Map | Latitude | Temperature C | Buildable | Ground water | Fertile / forest / oil / ore / fish | No |
|---|---|---|---|---|---|---|
| Archipelago | 37 | 8 to 30 | 16 % | 38 | 17 / 284 / 43 / 23 / 363 | |
| Barrier Island | -27 | 10 to 31 | 40 % | 25 | 33 / 168 / 62 / 12 / 306 | |
| Coast | 65 | -4 to 15 | 39 % | 21 | 18 / 174 / 28 / 22 / 211 | train |
| Corral Riches | 35 | 3 to 34 | 77 % | 84 | 47 / 172 / 81 / 64 / 124 | |
| Delta | 32 | -5 to 33 | 42 % | 32 | 33 / 421 / 18 / 30 / 87 | |
| Fjords | -52 | -6 to 18 | 21 % | 42 | 12 / 381 / 23 / 20 / 189 | |
| Highlands | 57 | -3 to 19 | 41 % | 38 | 29 / 179 / 30 / 26 / 139 | |
| Lakeland | 62 | -15 to 26 | 49 % | 29 | 29 / 468 / 27 / 26 / 177 | ship |
| Mountain Village | 47 | -12 to 27 | 21 % | 27 | 25 / 275 / 15 / 14 / 8 | ship |
| Plains | -44 | -4 to 23 | 31 % | 30 | 17 / 227 / 34 / 17 / 111 | |
| River Valley | 39 | -5 to 35 | 53 % | 29 | 24 / 305 / 18 / 19 / 8 | |
| San Francisco (needs its set) | 38 | 5 to 28 | 42 % | 34 | 18 / 69 / 38 / 23 / 147 | |
| Sunshine Peninsula | 0 | 11 to 27 | 60 % | 50 | 65 / 256 / 75 / 56 / 121 | |
| Tampere (needs the landmark set) | 61 | -13 to 24 | 66 % | 25 | 35 / 423 / 23 / 11 / 104 | |

Not known without the game, because nothing here has run yet: whether `menu.newGame` takes the object from a script as it does from the
screen (its fields are read in this order), whether a dialog of the new city holds the simulation (`br popups`), and where the
start tiles lie and what they hold. The map's list adds up all tiles; after the start `br city` names the start tiles.

## Wait for ready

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

## After any game exit: read the exit code (R15)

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

## Turning live reload off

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

## Crash dumps

ProcDump (Sysinternals) is at `..\tools\procdump\procdump64.exe` beside the repo (outside it, not tracked). For a bridge session,
start it once the game is READY, in the background: `procdump64 -accepteula -mp -e <Cities2 PID> <dump dir>`. It writes a minidump
with full memory only on an unhandled exception (`-e`). Point the dump dir at the session's field folder `logs\`. A dump is large
(several GB): keep it out of git and delete it after the triage. Origin: r56 had a native 0xC0000005 crash with no stack and no dump.
`soak-save.mjs --procdump` does this for a soak.

The game also keeps its own small dumps, without ProcDump:
`%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\.cache\backtrace\crashpad\reports\*.dmp`. Read one with the game
open or closed (nothing talks to the game):

```powershell
node tools\testbridge\minidump.mjs --jobs            # the newest dump; or give a file
node tools\testbridge\jobname.cjs 0x97c3df           # one address in lib_burst_generated.dll
```

`minidump.mjs` prints the exception, the registers and the module addresses on the crashed thread's stack. With `--jobs` it adds the
Burst job of each address in the game's library, and a `job:` line for the first address that only one job reaches. "A helper that
859 jobs share" says nothing about the cause: read the next address. The first use builds the list of names in about 10 s from the
installed game and the Burst package of the modding toolchain (`jobname-map.ps1`). The list lies in `Library/jobnames/`, which git
ignores. It holds names of the game, so never commit it. A game patch rebuilds it. A dump from before the patch gets a NOTE: its names
are wrong. Exception `0x0517a7ed` is Crashpad's own report at start-up, not a crash.
