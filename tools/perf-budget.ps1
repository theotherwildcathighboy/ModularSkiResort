<#
.SYNOPSIS
  Perf budget gate (release step, RELEASE-CHECKLIST section 8): the mod's cost per simulation step on the 1M-citizen test city, mod in
  against mod truly out, same sitting, with the step count pinned. FAIL when the cost per step is over the budget.

.DESCRIPTION
  Why this number: under the game's default Performance preference ("Balanced") the frame is N steps times the cost of one step, and
  the governor's N moves between sessions (3.0 to 4.3 at speed 3 on the same save), so frame ms cannot show a few ms of mod cost. With
  the preference "Simulation speed" N is pinned (6.00 at speed 3), and the cost per step is mean frame ms / N
  (docs/research/field/2026-12-18/perf-huge-4core/BISECT.md, reading 7; perf-r239/GAMECHECK.md section 2: r237 +2.8, r238 +1.9,
  r239 +1.1 ms per step). Affinity 0x55 (4 cores, no SMT siblings) stands in for a lesser CPU.

  Recipe (the r239 game check, scripted):
  1. Refuses while Cities2 runs, and unless `world.ps1 -World Status` reads PLAYER (the pack + the build under test laid over it). In
     any other world a dev copy in Mods would load with the "no ski" playset too, and "mod out" would not be out.
  2. Backs up Settings.coc and sets "performancePreference": "SimulationSpeed" (General Settings). The backup is restored at the end,
     whatever happens, and its hash is checked.
  3. A background watcher sets affinity 0x55 on every Cities2 process within 250 ms of its start (before the job system sizes its
     workers), and the affinity is read back before and after every window.
  4. Mod in: start-game.ps1 -Playset "MSR Base Test", load the save, popups cleared, autosave off, Options > Diagnostics off (the
     reply proves the mod is loaded), the resort camera, speed 3 (retried and read back), settle, windows of the bridge `perf` op.
  5. Quit, then mod out: the same with the playset "SRM Test MSR Base Test no ski" (the reply "SkiResortMod.Mod is not loaded"
     proves the mod is out). Then one more start on -PlaysetIn and a quit: the game boots into the last active playset, and the test
     set must stay "MSR Base Test".
  6. A window counts when it ran its length at speed 3 the whole time and N is within -NTolerance of -ExpectN. Else it is taken
     again (up to -Retakes times).
  7. Cost per step = mean over the in windows of meanMs / N minus the same for the out windows. PASS when it is at or below -BudgetMs.

  It takes about 25 minutes (two game starts, two loads of the 1M save, 2 x (settle + windows)). It writes nothing to the save
  (autosave off, no save op). Every reply, the window JSON, the logs of both sittings and result.json go to -Out.

  Exit 0 = PASS. 1 = FAIL: over the budget. 2 = refused (Cities2 runs, not a PLAYER world, Settings.coc not editable). 3 = no valid
  measurement (a start, a load, the mod-in or mod-out proof, or the windows failed): not a verdict, look at the log and run it again.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\perf-budget.ps1 -Label "r241/integration abc1234"
.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\perf-budget.ps1 -BudgetMs 2.0 -Windows 3 -WhatIf
#>
param(
    [string]$Save = 'SRM Huge City Test Case',
    [string]$PlaysetIn = 'MSR Base Test',
    [string]$PlaysetOut = 'SRM Test MSR Base Test no ski',
    [double]$BudgetMs = 2.0,             # proposed budget per step (r239 measured +1.1)
    [int64]$Affinity = 0x55,
    [int]$SettleSec = 120,
    [int]$WindowSec = 120,
    [int]$Windows = 2,                   # valid speed-3 windows per side
    [int]$Retakes = 2,                   # extra tries per window
    [double]$ExpectN = 6.0,              # steps per frame at speed 3 with the preference pinned
    [double]$NTolerance = 0.35,
    [string]$Camera = '{"op":"camera","wx":-4583,"wz":5498,"zoom":300,"yaw":123.8,"tilt":35}',
    [string]$Label = 'perf budget',
    [string]$Out,
    [switch]$WhatIf
)
# Continue, not Stop: in PowerShell 5.1 a native command's stderr line (bridge-call's retry note) turns into a terminating error under
# Stop. Every step checks its own result instead.
$ErrorActionPreference = 'Continue'

$bridge = Join-Path $PSScriptRoot 'testbridge'
$call = Join-Path $bridge 'bridge-call.mjs'
$userData = Join-Path $env:USERPROFILE 'AppData\LocalLow\Colossal Order\Cities Skylines II'
$settings = Join-Path $userData 'Settings.coc'

# The main checkout's docs/ (git-ignored: a linked worktree has none), as tools/docs-root.js resolves it.
function Get-DocsRoot {
    $own = Join-Path (Split-Path $PSScriptRoot -Parent) 'docs'
    if (Test-Path $own) { return $own }
    $common = (& git -C $PSScriptRoot rev-parse --git-common-dir 2>$null)
    if ($LASTEXITCODE -eq 0 -and $common) {
        $commonPath = $common.Trim()
        if (-not [IO.Path]::IsPathRooted($commonPath)) { $commonPath = Join-Path $PSScriptRoot $commonPath }
        $main = Join-Path (Split-Path ([IO.Path]::GetFullPath($commonPath)) -Parent) 'docs'
        if (Test-Path $main) { return $main }
    }
    return $own
}

if (-not $Out) {
    $Out = Join-Path (Get-DocsRoot) ("research\field\{0}\perf-budget-{1}" -f (Get-Date -Format 'yyyy-MM-dd'), (Get-Date -Format 'HHmmss'))
}

if ($WhatIf) {
    @(
        "WOULD check: Cities2 not running; world.ps1 -World Status reads PLAYER"
        "WOULD back up $settings and set performancePreference SimulationSpeed (restored at the end)"
        "WOULD watch affinity 0x$('{0:X}' -f $Affinity) on Cities2"
        "WOULD measure mod in ('$PlaysetIn') then mod out ('$PlaysetOut') on '$Save': settle $SettleSec s, $Windows x $WindowSec s at speed 3"
        "WOULD FAIL when (in - out) ms per step > $BudgetMs; output to $Out"
    ) | ForEach-Object { Write-Output $_ }
    exit 0
}

New-Item -ItemType Directory -Force -Path $Out | Out-Null
$logFile = Join-Path $Out 'perf-budget.log'
function Write-Log([string]$text) {
    $line = "$(Get-Date -Format 'HH:mm:ss') $text"
    Add-Content -LiteralPath $logFile -Value $line
    Write-Host $line   # not Write-Output: the functions below return values
}

# One bridge op (JSON text). base64 so PowerShell 5.1 keeps the quotes. --retry: a port that does not answer is tried again.
function Invoke-Bridge([string]$json, [int]$timeoutS = 60) {
    $b64 = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($json))
    $raw = (& node $call --retry 3 --timeout $timeoutS --op $b64 2>$null) -join ''
    try { return $raw | ConvertFrom-Json } catch { return [pscustomobject]@{ ok = $false; error = "unreadable reply: $raw" } }
}
function Invoke-BridgeJs([string]$expr, [int]$timeoutS = 90) {
    $b64 = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($expr))
    $raw = (& node $call --retry 3 --timeout $timeoutS --js $b64 2>$null) -join ''
    try { return $raw | ConvertFrom-Json } catch { return [pscustomobject]@{ ok = $false; error = "unreadable reply: $raw" } }
}
function Save-Reply([string]$file, $reply) { $reply | ConvertTo-Json -Depth 6 -Compress | Add-Content -LiteralPath (Join-Path $Out $file) }

# Sets the sim speed and reads it back: r239 lost two speed switches to a port that did not answer.
function Set-Speed([double]$speed, [string]$side) {
    for ($t = 1; $t -le 6; $t++) {
        Save-Reply "$side-speed.json" (Invoke-Bridge "{`"op`":`"sim`",`"speed`":$speed}")
        $now = Invoke-Bridge '{"op":"sim"}'
        if ($now.ok -and [math]::Abs([double]$now.speed - $speed) -lt 0.01) { return $true }
        Write-Log "speed $speed not taken (read $($now.speed)), try $t"
        Invoke-BridgeJs '(async()=>await __dclearPopups())()' 60 | Out-Null
        Start-Sleep -Seconds 5
    }
    return $false
}

function Get-GameAffinity {
    $p = Get-Process Cities2 -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $p) { return -1 }
    return [int64]$p.ProcessorAffinity
}

# The game, quit through its own menu (helpers.js __dexit), then waited for. Last resort after 3 minutes: the process is stopped.
function Stop-Game([string]$side) {
    $p = Get-Process Cities2 -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $p) { return }
    Save-Reply "$side-quit.json" (Invoke-BridgeJs '__dexit(5)' 90)
    & node (Join-Path $bridge 'game-exit.mjs') --pid $p.Id --wait 60 | Out-File -Append -LiteralPath (Join-Path $Out "$side-quit.txt")
    for ($i = 0; $i -lt 60; $i++) {
        if (-not (Get-Process Cities2 -ErrorAction SilentlyContinue)) { return }
        Start-Sleep -Seconds 2
    }
    Write-Log "$side : the game did not quit in 3 minutes; stopping the process"
    Get-Process Cities2 -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 10
}

# Settings.coc: "performancePreference": "SimulationSpeed" under General Settings (the key is absent at the default, Balanced).
function Set-PinnedPreference {
    $text = [IO.File]::ReadAllText($settings)
    if ($text -match '"performancePreference":\s*"[^"]*"') {
        $text = $text -replace '"performancePreference":\s*"[^"]*"', '"performancePreference": "SimulationSpeed"'
    } elseif ($text -match '("autoSaveCount":\s*"[^"]*")(\s*\r?\n)') {
        $text = $text -replace '("autoSaveCount":\s*"[^"]*")(\s*\r?\n)', ('$1,' + "`r`n" + '    "performancePreference": "SimulationSpeed"$2')
    } else {
        return $false
    }
    [IO.File]::WriteAllText($settings, $text, (New-Object Text.UTF8Encoding($false)))
    return ([IO.File]::ReadAllText($settings) -match '"performancePreference":\s*"SimulationSpeed"')
}

# One side: start on the playset, load, prove the mod in or out, settle, the windows. Returns the valid windows (or $null).
function Measure-Side([string]$side, [string]$playset, [bool]$modIn) {
    if (-not (Set-PinnedPreference)) { Write-Log "$side : Settings.coc has no autoSaveCount line to put the preference after"; return $null }
    $sideStart = Get-Date
    Write-Log "$side : start on playset '$playset'"
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'start-game.ps1') -Label "$Label $side" -Playset $playset |
        Out-File -LiteralPath (Join-Path $Out "$side-start.txt")
    if ($LASTEXITCODE -ne 0) { Write-Log "$side : start-game exit $LASTEXITCODE"; return $null }
    Write-Log "$side : load '$Save'"
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $bridge 'load-save.ps1') -Name $Save |
        Out-File -LiteralPath (Join-Path $Out "$side-load.txt")
    if ($LASTEXITCODE -ne 0) { Write-Log "$side : load-save exit $LASTEXITCODE"; return $null }
    Save-Reply "$side-pre.json" (Invoke-BridgeJs '(async()=>await __dclearPopups())()' 90)
    Save-Reply "$side-pre.json" (Invoke-Bridge '{"op":"autosave","on":false}')
    $diag = Invoke-Bridge '{"op":"modsetting","name":"DiagnosticMeasurements","value":false}'
    Save-Reply "$side-pre.json" $diag
    if ($modIn -and -not $diag.ok) { Write-Log "$side : the mod does not answer ($($diag.error)): not a mod-in sitting"; return $null }
    if (-not $modIn -and ($diag.ok -or "$($diag.error)" -notmatch 'is not loaded')) {
        Write-Log "$side : the mod is loaded (or the bridge did not say it is not): not a mod-out sitting ($($diag.error))"
        return $null
    }
    Save-Reply "$side-pre.json" (Invoke-Bridge $Camera)
    if (-not (Set-Speed 3 $side)) { Write-Log "$side : speed 3 not taken"; return $null }
    Write-Log "$side : settle $SettleSec s"
    Start-Sleep -Seconds $SettleSec

    $valid = @()
    for ($w = 1; $w -le $Windows; $w++) {
        $ok = $false
        for ($try = 0; $try -le $Retakes -and -not $ok; $try++) {
            $tag = "$side-w$w" + $(if ($try -gt 0) { "-retake$try" } else { '' })
            $affBefore = Get-GameAffinity
            if (-not (Set-Speed 3 $side)) { Write-Log "$tag : speed 3 not taken"; continue }
            Save-Reply "$tag-start.json" (Invoke-Bridge "{`"op`":`"perf`",`"action`":`"start`",`"label`":`"$tag`"}")
            $steady = $true
            $t0 = Get-Date
            while (((Get-Date) - $t0).TotalSeconds -lt $WindowSec) {
                Start-Sleep -Seconds ([math]::Min(15, [math]::Max(1, $WindowSec - [int](((Get-Date) - $t0).TotalSeconds))))
                $s = Invoke-Bridge '{"op":"sim"}'
                if (-not $s.ok -or [math]::Abs([double]$s.speed - 3) -ge 0.01) { $steady = $false }
            }
            $r = Invoke-Bridge '{"op":"perf","action":"read"}'
            Save-Reply "$tag.json" $r
            $affAfter = Get-GameAffinity
            $why = @()
            if (-not $r.ok -or $r.label -ne $tag) { $why += 'no window reply' }
            else {
                $n = if ([double]$r.fps -gt 0) { [double]$r.simFramesPerSecond / [double]$r.fps } else { 0 }
                if ([double]$r.seconds -lt 0.9 * $WindowSec -or [double]$r.seconds -gt 1.25 * $WindowSec) { $why += "ran $($r.seconds) s" }
                if ([math]::Abs([double]$r.simSpeed - 3) -ge 0.01) { $why += "speed $($r.simSpeed)" }
                if ([math]::Abs($n - $ExpectN) -gt $NTolerance) { $why += ("N {0:F2} (not pinned at {1})" -f $n, $ExpectN) }
            }
            if (-not $steady) { $why += 'the speed was not 3 the whole window' }
            if ($affBefore -ne $Affinity -or $affAfter -ne $Affinity) { $why += ('affinity {0:X} / {1:X}' -f $affBefore, $affAfter) }
            if ($why.Count -gt 0) { Write-Log "$tag : INVALID ($($why -join '; '))"; continue }
            $msStep = [double]$r.meanMs / $n
            Write-Log ("{0} : mean {1:F1} ms, N {2:F2}, {3:F2} ms per step" -f $tag, [double]$r.meanMs, $n, $msStep)
            $valid += [pscustomobject]@{ window = $tag; meanMs = [double]$r.meanMs; n = [math]::Round($n, 3); msPerStep = [math]::Round($msStep, 3); seconds = [double]$r.seconds }
            $ok = $true
        }
        if (-not $ok) { Write-Log "$side : window $w has no valid take"; return $null }
    }
    foreach ($f in @('Logs\SkiResortMod.Mod.log', 'Logs\Modding.log', 'Player.log')) {
        $src = Join-Path $userData $f
        if (Test-Path $src) { Copy-Item -LiteralPath $src -Destination (Join-Path $Out ("$side-" + (Split-Path $f -Leaf))) }
    }
    # The mod's own log is written only when the mod loads: a second proof of in / out.
    $modLog = Join-Path $userData 'Logs\SkiResortMod.Mod.log'
    $wrote = (Test-Path $modLog) -and ((Get-Item $modLog).LastWriteTime -gt $sideStart)
    if ($wrote -ne $modIn) { Write-Log "$side : SkiResortMod.Mod.log $(if ($wrote) { 'was' } else { 'was not' }) written in this sitting"; return $null }
    return , $valid
}

# ---- checks before anything changes ----
if (Get-Process Cities2 -ErrorAction SilentlyContinue) { Write-Log 'REFUSED: Cities2 runs (this gate starts and quits the game itself)'; exit 2 }
$world = (& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'world.ps1') -World Status -Json) -join ''
Set-Content -LiteralPath (Join-Path $Out 'world-before.json') -Value $world -Encoding utf8
try { $w = $world | ConvertFrom-Json } catch { $w = $null }
if (-not $w -or $w.world -ne 'PLAYER') {
    Write-Log "REFUSED: world.ps1 -World Status is not PLAYER ($(if ($w) { $w.line } else { $world })). Run tools\world.ps1 -World Player -Build dev first."
    exit 2
}
if (-not (Test-Path $settings)) { Write-Log "REFUSED: no Settings.coc at the game's user data folder"; exit 2 }
Write-Log "world: $($w.line)"

$backup = Join-Path $Out 'Settings.coc.backup'
Copy-Item -LiteralPath $settings -Destination $backup -ErrorAction Stop
$hashBefore = (Get-FileHash -LiteralPath $settings -Algorithm SHA256).Hash
$watcher = Start-Job -ArgumentList $Affinity, (Join-Path $Out 'affinity.log') -ScriptBlock {
    param([int64]$mask, [string]$log)
    while ($true) {
        foreach ($q in @(Get-Process Cities2 -ErrorAction SilentlyContinue)) {
            try {
                if ([int64]$q.ProcessorAffinity -ne $mask) {
                    $q.ProcessorAffinity = [IntPtr]$mask
                    Add-Content -LiteralPath $log -Value "$(Get-Date -Format 'HH:mm:ss') pid $($q.Id) affinity set to $('{0:X}' -f [int64]$q.ProcessorAffinity)"
                }
            } catch { }
        }
        Start-Sleep -Milliseconds 250
    }
}

$exit = 3
$switched = $false
$result = [ordered]@{ label = $Label; save = $Save; budgetMsPerStep = $BudgetMs; affinity = ('0x{0:X}' -f $Affinity); world = $w.line }
try {
    $in = Measure-Side 'in' $PlaysetIn $true
    Stop-Game 'in'
    if ($in) {
        $switched = $true
        $outSide = Measure-Side 'out' $PlaysetOut $false
        Stop-Game 'out'
        if ($outSide) {
            $inStep = ($in | Measure-Object -Property msPerStep -Average).Average
            $outStep = ($outSide | Measure-Object -Property msPerStep -Average).Average
            $delta = $inStep - $outStep
            $result.inWindows = $in
            $result.outWindows = $outSide
            $result.inMsPerStep = [math]::Round($inStep, 3)
            $result.outMsPerStep = [math]::Round($outStep, 3)
            $result.costMsPerStep = [math]::Round($delta, 3)
            $result.costPercent = [math]::Round(100 * $delta / $outStep, 2)
            $verdict = if ($delta -le $BudgetMs) { 'PASS' } else { 'FAIL' }
            $result.verdict = $verdict
            $exit = if ($verdict -eq 'PASS') { 0 } else { 1 }
            Write-Log ("perf-budget: {0} | mod in {1:F2} ms per step, mod out {2:F2}, cost {3:+0.00;-0.00} ms per step ({4:+0.0;-0.0} %), budget {5:F1}" -f
                $verdict, $inStep, $outStep, $delta, (100 * $delta / $outStep), $BudgetMs)
        }
    }
    if ($exit -eq 3) { $result.verdict = 'NO MEASUREMENT'; Write-Log 'perf-budget: NO MEASUREMENT (see the lines above); not a verdict, run it again' }
} finally {
    if (Get-Process Cities2 -ErrorAction SilentlyContinue) { Stop-Game 'cleanup' }
    if ($switched) {
        Write-Log "back to playset '$PlaysetIn' (the game boots into the last active one)"
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'start-game.ps1') -Label "$Label restore playset" -Playset $PlaysetIn |
            Out-File -LiteralPath (Join-Path $Out 'restore-start.txt')
        $result.playsetRestored = ($LASTEXITCODE -eq 0)
        if ($LASTEXITCODE -ne 0) { Write-Log "start-game -Playset '$PlaysetIn' exit ${LASTEXITCODE}: pick '$PlaysetIn' by hand" }
        Stop-Game 'restore'
    }
    Stop-Job $watcher -ErrorAction SilentlyContinue
    Remove-Job $watcher -Force -ErrorAction SilentlyContinue
    Copy-Item -LiteralPath $backup -Destination $settings -Force
    $hashAfter = (Get-FileHash -LiteralPath $settings -Algorithm SHA256).Hash
    $result.settingsRestored = ($hashAfter -eq $hashBefore)
    Write-Log "Settings.coc restored: $(if ($hashAfter -eq $hashBefore) { 'byte-identical' } else { 'HASH DIFFERS, check it' })"
    $result | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $Out 'result.json') -Encoding utf8
    Write-Log "evidence: $Out"
}
exit $exit
