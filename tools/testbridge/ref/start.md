# Starting, stopping and focus

Part of the test bridge's reference (quick start and the list of all sections: [README.md](../README.md)). Here: install, start-game.ps1, playset, focus, READY, live reload, exit codes, crash dumps.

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
