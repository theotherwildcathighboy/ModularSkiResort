# Starts Cities2 without the launcher (testbridge README "Starting the game without the launcher"), after it copies the logs of the
# previous start aside. The game overwrites Player.log, Modding.log, SkiResortMod.Mod.log and the other *.log files at every start, so
# evidence from one start is gone after the next (2026-11-20: a "Mod failed to load" notice could not be traced). Use this script for
# every game start.
#   -Label   who starts it and why (folder name part), for example "r4-tex import Q"
#   -NoStart only archive (for example right after the game exits)
#   -Keep    archive folders kept (oldest are deleted first), default 40
#   -Editor  start in the Editor (adds --startEditor; Editor imports and the bridge `package` op need it)
#   -Playset <name>  make sure the game runs with this playset (for example "MSR Base Test"). The game boots into the LAST ACTIVE
#            playset, so without this a test can silently run on the wrong mod set (2026-12-02). After the start it waits for the
#            bridge READY, then runs playset.ps1 -Action Ensure (the game's own Paradox SDK, T221; nothing edits playset_config.json).
#            If it had to switch: the switch closes the game, so it waits for the exit and Steam's cloud upload, starts the game again
#            and checks the playset once more. It returns at READY with the right playset. Needs the test bridge in the active playset.
# Archive: <game user data>\LogArchive\<yyyyMMdd-HHmmss>_<label>\ with the top-level *.log (Player.log, Player-prev.log), Logs\*.log
# (Modding.log, SkiResortMod.Mod.log, SceneFlow.log, the other mods' logs) and START.txt (label, world status).
# Exit 0 = archived (and started; with -Playset: READY on that playset), 1 = Cities2 already runs, 2 = no logs and nothing to do,
#      4 = -Playset: no READY / bridge unreachable, 5 = -Playset: switched but the game did not close (quit it, run again),
#      6 = -Playset: still the wrong playset after the restart.
param(
    [string]$Label = 'start',
    [switch]$NoStart,
    [switch]$Editor,
    [string]$Playset,
    [switch]$AfterSwitch,   # internal: the restart after a playset switch (no second switch)
    [int]$Keep = 40
)
$ErrorActionPreference = 'Stop'

if (Get-Process Cities2 -ErrorAction SilentlyContinue) { Write-Output 'start-game: Cities2 already runs; archive skipped, nothing started'; exit 1 }

$data = Join-Path $env:USERPROFILE 'AppData\LocalLow\Colossal Order\Cities Skylines II'
$logs = @(Get-ChildItem -Path $data -Filter '*.log' -File -ErrorAction SilentlyContinue) +
        @(Get-ChildItem -Path (Join-Path $data 'Logs') -Filter '*.log' -File -ErrorAction SilentlyContinue)
$safe = ($Label -replace '[^A-Za-z0-9._-]+', '-').Trim('-')
if ($safe.Length -gt 40) { $safe = $safe.Substring(0, 40) }
$root = Join-Path $data 'LogArchive'

if ($logs.Count -gt 0) {
    $dir = Join-Path $root ((Get-Date -Format 'yyyyMMdd-HHmmss') + '_' + $safe)
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    New-Item -ItemType Directory -Force -Path (Join-Path $dir 'Logs') | Out-Null
    foreach ($f in $logs) {
        $to = if ($f.DirectoryName -eq $data) { $dir } else { Join-Path $dir 'Logs' }
        Copy-Item -LiteralPath $f.FullName -Destination $to
    }
    $world = ''
    $worldPs1 = Join-Path $PSScriptRoot 'world.ps1'
    if (Test-Path $worldPs1) {
        try { $world = (& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $worldPs1 -World Status 2>&1) -join ' ' } catch { $world = "world status failed: $_" }
    }
    $newest = ($logs | Sort-Object LastWriteTime -Descending | Select-Object -First 1).LastWriteTime
    @(
        "label: $Label"
        "archived: $(Get-Date -Format 's') (logs of the start before this one; newest log written $($newest.ToString('s')))"
        "files: $($logs.Count)"
        "world now: $world"
    ) | Set-Content -Path (Join-Path $dir 'START.txt') -Encoding UTF8
    Write-Output "start-game: $($logs.Count) log(s) archived to $dir"

    $old = @(Get-ChildItem -Path $root -Directory | Sort-Object Name -Descending | Select-Object -Skip $Keep)
    foreach ($o in $old) { Remove-Item -LiteralPath $o.FullName -Recurse -Force }
    if ($old.Count -gt 0) { Write-Output "start-game: $($old.Count) old archive folder(s) removed (keep $Keep)" }
} elseif ($NoStart) {
    Write-Output 'start-game: no logs found, nothing to do'; exit 2
}

if ($NoStart) { exit 0 }

$env:SteamAppId = '949230'; $env:SteamGameId = '949230'; $env:SteamOverlayGameId = '949230'
$g = 'C:\Program Files (x86)\Steam\steamapps\common\Cities Skylines II'
$gameArgs = @('--developerMode', '--uiDeveloperMode')
if ($Editor) { $gameArgs += '--startEditor' }
Start-Process -FilePath "$g\Cities2.exe" -WorkingDirectory $g -ArgumentList $gameArgs | Out-Null
if ($Editor) { Write-Output 'start-game: Cities2 started in the Editor (wait for "Workspace" in the UI; the first 9444 reply comes earlier)' }
elseif (-not $Playset) { Write-Output 'start-game: Cities2 started (port 9444 opens after 1 to 2 minutes; then testbridge\wait-ready.ps1)' }
if (-not $Playset) { exit 0 }

# -Playset: READY, then Ensure; on a switch, wait for the exit + cloud upload and start again (once).
$ps = 'powershell.exe'
$psArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File')
Start-Sleep -Seconds 5   # wait-ready exits 2 if it runs before the process shows up
& $ps @psArgs (Join-Path $PSScriptRoot 'testbridge\wait-ready.ps1') | ForEach-Object { Write-Output "  $_" }
if ($LASTEXITCODE -ne 0) { Write-Output "start-game: no bridge READY (wait-ready exit $LASTEXITCODE); playset '$Playset' not checked"; exit 4 }
& $ps @psArgs (Join-Path $PSScriptRoot 'playset.ps1') -Action Ensure -Name $Playset | ForEach-Object { Write-Output "  $_" }
$ensure = $LASTEXITCODE
if ($ensure -eq 0) { Write-Output "start-game: READY on playset '$Playset'"; exit 0 }
if ($ensure -ne 3) { Write-Output "start-game: playset check failed (playset.ps1 exit $ensure)"; exit 4 }
if ($AfterSwitch) { Write-Output "start-game: playset still not '$Playset' after the restart; stop and check the Paradox Mods screen"; exit 6 }

Write-Output "start-game: switched to '$Playset'; the switch closes the game, waiting for the exit (up to 5 min)"
$t0 = Get-Date
while ((Get-Process Cities2 -ErrorAction SilentlyContinue) -and ((Get-Date) - $t0).TotalSeconds -lt 300) { Start-Sleep -Seconds 3 }
if (Get-Process Cities2 -ErrorAction SilentlyContinue) { Write-Output 'start-game: the game did not close after the switch; quit it from the menu, then run this script again'; exit 5 }
$exited = Get-Date

# Steam uploads the cloud files after the exit; a start before "Upload complete" makes each save throw an IOException dialog (README).
$cloud = 'C:\Program Files (x86)\Steam\logs\cloud_log.txt'
$t0 = Get-Date
$uploaded = $false
while (-not $uploaded -and ((Get-Date) - $t0).TotalSeconds -lt 120) {
    Start-Sleep -Seconds 2
    if (Test-Path $cloud) {
        foreach ($line in (Get-Content -LiteralPath $cloud -Tail 40)) {
            if ($line -match '^\[(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d)\] \[AppID 949230\] Upload complete' -and
                [datetime]::ParseExact($Matches[1], 'yyyy-MM-dd HH:mm:ss', $null) -ge $exited.AddSeconds(-5)) { $uploaded = $true }
        }
    }
}
Write-Output "start-game: Steam cloud upload $(if ($uploaded) { 'complete' } else { 'not seen in 120 s (starting anyway)' })"

$again = @('-Label', "$Label after playset switch", '-Playset', $Playset, '-AfterSwitch', '-Keep', $Keep)
if ($Editor) { $again += '-Editor' }
& $ps @psArgs $PSCommandPath @again
exit $LASTEXITCODE
