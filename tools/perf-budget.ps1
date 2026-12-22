# perf-budget.ps1: the release perf gate. What the mod costs per simulation step on the 1M-citizen test city, against the noise of the method.
# -Method toggle (default): the mod's systems on and off inside one running game, in balanced blocks (on off off on, then off on on off).
# -Method launch: mod in against mod out (another playset), one game start each. It also sees what a toggle cannot, but launches differ.
# Needs a PLAYER world with the build under test, deploy-check clean, game closed. It starts and quits the game and restores what it sets.
# Exit 0 PASS, 1 FAIL, 2 refused, 3 no valid measurement (a take failed, the noise is too high, or the cost is too near the limit to tell).
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File tools\perf-budget.ps1 [-Method launch] [-WhatIf | -SelfTest | -Replay <run folders>]
# Method, noise, limits and evidence: tools/testbridge/ref/measuring.md "Perf budget gate".
param(
    [string]$Save = 'SRM Huge City Test Case',   # only read: the run loads a byte copy of it
    [ValidateSet('toggle', 'launch')][string]$Method = 'toggle',
    [string]$PlaysetIn = 'MSR Base Test',
    [string]$PlaysetOut = 'SRM Test MSR Base Test no ski',
    [string]$Order,                      # sittings; default in,in (toggle) or in,out,out,in (launch: the k-th in and the k-th out are a pair)
    [int]$Blocks = 2,                    # toggle: blocks of four windows per sitting
    [int]$Windows = 2,                   # launch: windows per sitting
    [double]$BaselineMs = 0.13,          # ms per step the released mod is known to cost
    [double]$WindowSd = 0.40,            # expected noise, ms per step: one window inside one game process
    [double]$LaunchSd = 0.65,            # expected noise, ms per step: one game start against another
    [int64]$Affinity = 0x55,
    [int]$SettleSteps = 9400,            # simulation steps from the load to the first window (the cost per step falls until then)
    [int]$StrideSteps = 4000,            # launch: steps from one window start to the next, the same in every sitting
    [int]$SwitchSec = 45,                # toggle: after each switch, before the window
    [int]$WindowSec = 120,
    [int]$Retakes = 2,                   # extra tries per window
    [double]$ExpectN = 6.0,              # steps per frame at speed 3 with the preference pinned
    [double]$NTolerance = 0.35,
    [string]$Camera = '{"op":"camera","wx":-4583,"wz":5498,"zoom":300,"yaw":123.8,"tilt":35}',
    [string]$Note = '',                  # free text for result.json; the build is named by deploy-check (stamp, commit)
    [string]$Out,
    [string]$Replay,                     # offline: the verdict over the result.json of earlier runs (comma separated: their pairs are pooled)
    [switch]$WhatIf,
    [switch]$SelfTest                    # offline: verdict rule on planted and recorded numbers, block layout, restore, mod set, own-game rule
)
# Continue, not Stop: in PowerShell 5.1 a native command's stderr line (bridge-call's retry note) turns into a terminating error under
# Stop. Every step checks its own result instead.
$ErrorActionPreference = 'Continue'

$bridge = Join-Path $PSScriptRoot 'testbridge'
$call = Join-Path $bridge 'bridge-call.mjs'
$userData = Join-Path $env:USERPROFILE 'AppData\LocalLow\Colossal Order\Cities Skylines II'
$settings = Join-Path $userData 'Settings.coc'
if (-not $Order) { $Order = if ($Method -eq 'toggle') { 'in,in' } else { 'in,out,out,in' } }
$sittings = @($Order -split ',' | ForEach-Object { $_.Trim().ToLower() } | Where-Object { $_ })
# deploy-check rows that need a game start of the build (the log of the current start): not refused while the game is closed
$needsStart = @('log-stamp', 'log-time', 'ui-source', 'bridge-log')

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

$badOrder = @($sittings | Where-Object { $_ -ne 'in' -and $_ -ne 'out' })
$nIn = @($sittings | Where-Object { $_ -eq 'in' }).Count
$nOut = @($sittings | Where-Object { $_ -eq 'out' }).Count
$orderOk = $badOrder.Count -eq 0 -and $nIn -ge 1 -and $sittings[0] -eq 'in' -and $(if ($Method -eq 'toggle') { $nOut -eq 0 } else { $nOut -eq $nIn })
if (-not $orderOk) {
    Write-Output "perf-budget: -Order '$Order': toggle takes in sittings only; launch takes as many out as in sittings and starts with in"
    exit 2
}

# ---- the verdict ----
$z95 = 1.645
# One-sided 95 % points by degrees of freedom (1 to 11): the largest spread the expected noise explains, as a factor on it; Student's t.
$spreadFactor = @(1.96, 1.73, 1.61, 1.54, 1.49, 1.45, 1.42, 1.39, 1.37, 1.35, 1.34)
$t95 = @(6.31, 2.92, 2.35, 2.13, 2.02, 1.94, 1.89, 1.86, 1.83, 1.81, 1.80)

# The differences (on - off per block, or in - out per pair) against the baseline and the expected SD of one difference.
# Limit = baseline + 2 margins, one margin = 1.645 standard errors. PASS: the whole 95 % bound is under the limit. FAIL: it is over it.
function Get-Verdict($diffs, [double]$sdOne, [double]$baseline, [int]$minCount) {
    $d = @($diffs | ForEach-Object { [double]$_ })
    $n = $d.Count
    $v = [ordered]@{ verdict = 'NO MEASUREMENT'; why = ''; count = $n; cost = $null; margin = $null; limit = $null; passAt = $null; failOver = $null; spread = $null; spreadMax = $null }
    if ($n -lt $minCount) { $v.why = "$n differences, at least $minCount needed"; return [pscustomobject]$v }
    $cost = ($d | Measure-Object -Average).Average
    $sum = 0.0
    foreach ($x in $d) { $sum += ($x - $cost) * ($x - $cost) }
    $spread = [math]::Sqrt($sum / ($n - 1))
    $df = [math]::Min($n - 1, $spreadFactor.Count) - 1
    $margin = $z95 * $sdOne / [math]::Sqrt($n)
    $limit = $baseline + 2 * $margin
    $spreadMax = $sdOne * $spreadFactor[$df]
    $v.cost = [math]::Round($cost, 3); $v.margin = [math]::Round($margin, 3); $v.limit = [math]::Round($limit, 3)
    $v.passAt = [math]::Round($limit - $margin, 3); $v.failOver = [math]::Round($limit + $margin, 3)
    $v.spread = [math]::Round($spread, 3); $v.spreadMax = [math]::Round($spreadMax, 3)
    if ($spread -gt $spreadMax) {
        if ($cost - $t95[$df] * $spread / [math]::Sqrt($n) -gt $limit) { $v.verdict = 'FAIL'; $v.why = 'noisy, and over the limit even with the noise it showed' }
        else { $v.why = 'the noise is too high: the differences spread more than this method does' }
    } elseif ($cost -lt $baseline - 3 * $margin) { $v.why = 'the mod reads as a gain far beyond the noise: something else changed between the windows' }
    elseif ($cost -le $limit - $margin) { $v.verdict = 'PASS'; $v.why = 'under the limit with 95 % confidence' }
    elseif ($cost -gt $limit + $margin) { $v.verdict = 'FAIL'; $v.why = 'over the limit with 95 % confidence' }
    else { $v.why = 'too near the limit to tell' }
    return [pscustomobject]$v
}
# One difference: a block is (on + on - off - off) / 2, so its SD is that of one window; a pair is one launch minus another.
function Get-MethodVerdict([string]$how, $diffs) {
    if ($how -eq 'toggle') { return Get-Verdict $diffs $WindowSd $BaselineMs 3 }
    return Get-Verdict $diffs ($LaunchSd * [math]::Sqrt(2)) $BaselineMs 2
}
function Get-VerdictExit([string]$verdict) { if ($verdict -eq 'PASS') { 0 } elseif ($verdict -eq 'FAIL') { 1 } else { 3 } }
function Format-Verdict([string]$how, $v) {
    if ($null -eq $v.cost) { return "$($v.verdict) | $how | $($v.why)" }
    return ('{0} | {1} | cost {2:+0.00;-0.00} ms per step over {3} differences (spread {4:F2}, at most {5:F2}) | limit {6:F2}: PASS up to {7:F2}, FAIL over {8:F2} | {9}' -f
        $v.verdict, $how, $v.cost, $v.count, $v.spread, $v.spreadMax, $v.limit, $v.passAt, $v.failOver, $v.why)
}
# The states of block $block (0-based) of sitting $sitting (0-based). Both layouts cancel a linear drift; alternating them evens out who is first.
function Get-BlockLayout([int]$sitting, [int]$block) {
    if (($sitting + $block) % 2 -eq 0) { return @('on', 'off', 'off', 'on') }
    return @('off', 'on', 'on', 'off')
}
# on minus off of one block; $null unless it holds two valid windows of each state.
function Get-BlockCost($windows) {
    $on = @($windows | Where-Object { $_.state -eq 'on' }); $off = @($windows | Where-Object { $_.state -eq 'off' })
    if ($on.Count -ne 2 -or $off.Count -ne 2) { return $null }
    return ($on[0].msPerStep + $on[1].msPerStep - $off[0].msPerStep - $off[1].msPerStep) / 2
}
# The differences in a result.json: the blocks of a toggle run, or the k-th in sitting minus the k-th out sitting.
function Get-ResultDiffs($r) {
    if ($r.blocks) { return , @($r.blocks | ForEach-Object { [double]$_.costMsPerStep }) }
    $in = @($r.sittings | Where-Object { $_.sitting -like 'in*' }); $out = @($r.sittings | Where-Object { $_.sitting -like 'out*' })
    $d = @()
    for ($k = 0; $k -lt [math]::Min($in.Count, $out.Count); $k++) { $d += [double]$in[$k].msPerStep - [double]$out[$k].msPerStep }
    return , $d
}

if ($Replay) {
    $all = @(); $hows = @()
    foreach ($dir in @($Replay -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })) {
        $file = Join-Path $dir 'result.json'
        if (-not (Test-Path -LiteralPath $file)) { Write-Output "perf-budget: no result.json in $dir"; exit 2 }
        $r = Get-Content -Raw -LiteralPath $file | ConvertFrom-Json
        $how = if ($r.blocks) { 'toggle' } else { 'launch' }
        $diffs = Get-ResultDiffs $r
        $all += $diffs; $hows += $how
        $v = Get-MethodVerdict $how $diffs
        Write-Output "$(Split-Path $dir -Leaf) (then: $($r.verdict)): $(Format-Verdict $how $v)"
    }
    if (@($hows | Select-Object -Unique).Count -gt 1) { Write-Output 'perf-budget: runs of two methods are not pooled'; exit 2 }
    if ($hows.Count -gt 1) {
        $v = Get-MethodVerdict $hows[0] $all
        Write-Output "pooled: $(Format-Verdict $hows[0] $v)"
    }
    exit (Get-VerdictExit $v.verdict)
}

if ($WhatIf) {
    @(
        "WOULD check: Cities2 not running; world.ps1 -World Status reads PLAYER, playset OK, bridge on; deploy-check.ps1 has no FAIL and no STALE but $($needsStart -join ' / ')"
        "WOULD back up $settings and set performancePreference SimulationSpeed (restored at the end)"
        "WOULD watch affinity 0x$('{0:X}' -f $Affinity) on Cities2"
        "WOULD load a byte copy of '$Save' (made with the game closed, kept for the next run; the original's hash is compared after)"
        "WOULD run the sittings $($sittings -join ' > ') (in = '$PlaysetIn', out = '$PlaysetOut'): settle $SettleSteps steps, then $(if ($Method -eq 'toggle') { "$Blocks blocks of 4 x $WindowSec s, the mod's systems switched on and off" } else { "$Windows x $WindowSec s at the same steps in every sitting" }), speed 3"
        "WOULD after the first READY: deploy-check ALL PASS, the same stamp and commit; every sitting: autosave off (checked), the mod set against the first in sitting"
        "WOULD judge with $(if ($Method -eq 'toggle') { $p = Get-MethodVerdict 'toggle' (@($BaselineMs) * ($sittings.Count * $Blocks)) } else { $p = Get-MethodVerdict 'launch' (@($BaselineMs) * $nIn) })$(if ($null -eq $p.limit) { $p.why } else { "limit $($p.limit) ms per step: PASS up to $($p.passAt), FAIL over $($p.failOver), between them no verdict" }); output to $Out"
        "WOULD at the end: Diagnostics as it was, the playset that was active before, Settings.coc byte-identical; report any new save file"
    ) | ForEach-Object { Write-Output $_ }
    exit 0
}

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

# copy-save.mjs: the copy the run loads, and after the run the original's hash.
function Invoke-CopySave([string[]]$arguments) {
    $raw = (& node (Join-Path $bridge 'copy-save.mjs') @arguments 2>$null) -join ''
    try { return $raw | ConvertFrom-Json } catch { return [pscustomobject]@{ ok = $false; error = "unreadable reply: $raw" } }
}

# deploy-check.ps1, its output kept. Returns rows (status, name), the summary line, the deployed stamp and commit, the exit code.
function Invoke-DeployCheck([string]$file) {
    $lines = @(& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'deploy-check.ps1'))
    $code = $LASTEXITCODE
    $lines | Out-File -LiteralPath (Join-Path $Out $file)
    $rows = @()
    $stamp = ''; $commit = ''; $summary = ''
    foreach ($l in $lines) {
        if ("$l" -match '^(PASS|STALE|UNKNOWN|FAIL)\s+(\S+)') { $rows += [pscustomobject]@{ status = $Matches[1]; name = $Matches[2] } }
        if ("$l" -match '^\S+\s+deploy\s.*stamp (\S+), commit ([0-9a-f+]+|nogit)') { $stamp = $Matches[1]; $commit = $Matches[2] }
        if ("$l" -like 'SUMMARY*') { $summary = "$l" }
    }
    return [pscustomobject]@{ code = $code; rows = $rows; summary = $summary; stamp = $stamp; commit = $commit }
}

# Sets the sim speed and reads it back (a switch can be lost to a port that did not answer).
function Set-Speed([double]$speed, [string]$tag) {
    for ($t = 1; $t -le 6; $t++) {
        Save-Reply "$tag-speed.json" (Invoke-Bridge "{`"op`":`"sim`",`"speed`":$speed}")
        $now = Invoke-Bridge '{"op":"sim"}'
        if ($now.ok -and [math]::Abs([double]$now.speed - $speed) -lt 0.01) { return $true }
        Write-Log "speed $speed not taken (read $($now.speed)), try $t"
        Invoke-BridgeJs '(async()=>await __dclearPopups())()' 60 | Out-Null
        Start-Sleep -Seconds 5
    }
    return $false
}

function Get-GameAffinity {
    $p = if ($script:gamePid) { Get-Process -Id $script:gamePid -ErrorAction SilentlyContinue } else { $null }
    if (-not $p) { return -1 }
    return [int64]$p.ProcessorAffinity
}

# Only the game this run started is ever quit: $script:gamePid, set by Start-OurGame. Any other Cities2 (the owner started one during
# the run) is left alone; the run is then abandoned (exit 3, $script:foreignGame).
# Start-OurGame: start-game.ps1 with the claim flag up, so the affinity watcher pins only a game booted in that window. Ours = a Cities2
# started inside the window (a switch boots twice; the second boot runs at the end). Returns start-game's exit code.
function Start-OurGame([string]$label, [string]$playset, [string]$file) {
    $script:gamePid = $null
    $from = Get-Date
    New-Item -ItemType File -Force -Path $claimFlag | Out-Null
    try {
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'start-game.ps1') -Label $label -Playset $playset |
            Out-File -LiteralPath (Join-Path $Out $file)
        $code = $LASTEXITCODE
    } finally { Remove-Item -LiteralPath $claimFlag -ErrorAction SilentlyContinue }
    $procs = @(Get-Process Cities2 -ErrorAction SilentlyContinue | ForEach-Object { [pscustomobject]@{ Id = $_.Id; StartTime = $_.StartTime } })
    $script:gamePid = Get-OurGamePid $procs $from (Get-Date)
    return $code
}

# The PID of the one Cities2 started between $from and $to, or $null (none, or more than one process runs).
function Get-OurGamePid($procs, [datetime]$from, [datetime]$to) {
    $procs = @($procs)
    if ($procs.Count -ne 1) { return $null }
    $q = $procs[0]
    if ($null -eq $q.StartTime -or $q.StartTime -lt $from.AddSeconds(-1) -or $q.StartTime -gt $to) { return $null }
    return $q.Id
}

# What Stop-Game does: 'none' (no game), 'quit' (only our game runs), 'foreign' (any other Cities2 runs).
function Get-StopDecision($runningIds, $ourPid) {
    $ids = @($runningIds)
    if ($ids.Count -eq 0) { return 'none' }
    if ($null -eq $ourPid -or $ids.Count -ne 1 -or $ids[0] -ne $ourPid) { return 'foreign' }
    return 'quit'
}

# Quit through the game's own menu (helpers.js __dexit), then wait. Last resort after 3 minutes: our process (by PID) is stopped.
# helpers.js comes in with load-save; a boot that stays at the main menu has none, so inject it first. Without __dexit the page quits
# with app.exitApplication, as __dexit does at the main menu. The exit line must be newer than this quit: Windows reuses PIDs.
function Stop-Game([string]$tag) {
    $running = @(Get-Process Cities2 -ErrorAction SilentlyContinue)
    $decision = Get-StopDecision @($running | ForEach-Object { $_.Id }) $script:gamePid
    if ($decision -eq 'none') { return }
    if ($decision -eq 'foreign') {
        $script:foreignGame = $true
        Write-Log "$tag : a Cities2 this run did not start runs (pid $(($running | ForEach-Object { $_.Id }) -join ', '); ours $(if ($script:gamePid) { $script:gamePid } else { 'none' })): left alone, the run is abandoned"
        foreach ($q in $running) {
            if ($q.Id -ne $script:gamePid) { try { $q.ProcessorAffinity = [IntPtr]$fullMask } catch { } }   # undo a pin by the watcher
        }
        return
    }
    $p = $running[0]
    $since = (Get-Date).AddSeconds(-2).ToString('yyyy-MM-ddTHH:mm:ss')
    Remove-Item -LiteralPath (Join-Path $Out "$tag-quit.json") -ErrorAction SilentlyContinue
    & node $call --retry 3 --inject (Join-Path $bridge 'helpers.js') 2>$null | Out-Null
    Save-Reply "$tag-quit.json" (Invoke-BridgeJs ("typeof __dexit === 'function' ? __dexit(5) : (setTimeout(() => engine.trigger('app.exitApplication'), 500), " +
        "'app.exitApplication (no helpers)')") 90)
    & node (Join-Path $bridge 'game-exit.mjs') --pid $p.Id --since $since --wait 60 | Out-File -LiteralPath (Join-Path $Out "$tag-quit.txt")
    for ($i = 0; $i -lt 60; $i++) {
        if (-not (Get-Process -Id $p.Id -ErrorAction SilentlyContinue)) { $script:gamePid = $null; return }
        Start-Sleep -Seconds 2
    }
    Write-Log "$tag : the game (pid $($p.Id)) did not quit in 3 minutes; stopping that process"
    Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
    $script:gamePid = $null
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

# The mod set of this sitting: the code mods the game loaded (Modding.log "Loaded <name>, Version="), the UI modules ("Registered UI
# Module ... from <name>") and the bridge's READY counts (code = loaded code mods; enabled = loaded code mods + UI module assets,
# ModManager.ListModsEnabled). Asset-only mods show in neither: they are not compared (they run no systems).
function Get-ModSet {
    $names = @(); $ui = @()
    $modding = Join-Path $userData 'Logs\Modding.log'
    if (Test-Path $modding) {
        foreach ($l in [IO.File]::ReadAllLines($modding)) {
            if ($l -match '\]\s+Loaded ([^,\s]+), Version=') { $names += $Matches[1] }
            if ($l -match 'Registered UI Module .* from (\S+) \(UIModuleAsset') { $ui += $Matches[1] }
        }
    }
    $st = Invoke-Bridge '{"op":"status"}'
    $mods = $null
    if ($st.ok -ne $false -and $st.ready -and $st.ready.parts) { $mods = $st.ready.parts.mods }
    return [pscustomobject]@{ names = @($names | Sort-Object -Unique); ui = @($ui | Sort-Object -Unique); enabled = $(if ($mods) { [int]$mods.enabled } else { -1 }); code = $(if ($mods) { [int]$mods.code } else { -1 }) }
}

# Names in one list and not the other: '<=name' missing here, '=>name' extra here (empty lists allowed, unlike Compare-Object).
function Get-SetDiff($want, $have) {
    $w = @($want | Where-Object { $_ }); $h = @($have | Where-Object { $_ })
    $d = @($w | Where-Object { $h -notcontains $_ } | ForEach-Object { "<=$_" }) + @($h | Where-Object { $w -notcontains $_ } | ForEach-Object { "=>$_" })
    return , $d
}

# The first in sitting's mod set is the reference: an in sitting must equal it, an out sitting must be it minus SkiResortMod (its code
# mod and its UI module).
function Test-ModSet($set, [bool]$modIn) {
    $ref = $script:refSet
    if (-not $ref) { return '' }
    if (@($set.names).Count -eq 0) { return 'no code mod read from Modding.log' }
    $wantNames = if ($modIn) { $ref.names } else { @($ref.names | Where-Object { $_ -ne 'SkiResortMod' }) }
    $wantUi = if ($modIn) { $ref.ui } else { @($ref.ui | Where-Object { $_ -ne 'SkiResortMod' }) }
    $dCode = 0; $dEnabled = 0
    if (-not $modIn) { $dCode = 1; $dEnabled = 1; if (@($ref.ui) -contains 'SkiResortMod') { $dEnabled = 2 } }
    $why = @()
    $diff = Get-SetDiff $wantNames $set.names
    if ($diff.Count -gt 0) { $why += "code mods differ ($($diff -join ' '); <= missing here, => extra here)" }
    $uiDiff = Get-SetDiff $wantUi $set.ui
    if ($uiDiff.Count -gt 0) { $why += "UI modules differ ($($uiDiff -join ' '))" }
    if ($set.code -ne $ref.code - $dCode) { $why += "code mods (bridge) $($set.code), want $($ref.code - $dCode)" }
    if ($set.enabled -ne $ref.enabled - $dEnabled) { $why += "enabled (code + UI modules) $($set.enabled), want $($ref.enabled - $dEnabled)" }
    return ($why -join '; ')
}

# Waits at speed 3 until the simulation reaches step $target. Windows start at steps, not at seconds: the city's cost follows its clock.
function Wait-SimStep([int64]$target, [string]$tag, [int]$timeoutS = 1500) {
    $t0 = Get-Date
    while (((Get-Date) - $t0).TotalSeconds -lt $timeoutS) {
        $s = Invoke-Bridge '{"op":"sim"}'
        if ($s.ok -and [int64]$s.frameIndex -ge $target) { return $true }
        if ($s.ok -and [math]::Abs([double]$s.speed - 3) -ge 0.01 -and -not (Set-Speed 3 $tag)) { break }
        Start-Sleep -Seconds 3
    }
    Write-Log "$tag : step $target not reached (last read $($s.frameIndex))"
    return $false
}

# Switches every system of the mod and reads the reply: off leaves none enabled, on brings back exactly the ones the last off took.
function Set-ModSystems([string]$state, [string]$tag) {
    $on = $state -eq 'on'
    $r = Invoke-Bridge "{`"op`":`"perf`",`"action`":`"modSystems`",`"enabled`":$(if ($on) { 'true' } else { 'false' })}"
    Save-Reply "$tag-modsystems.json" $r
    $ok = $r.ok -and $(if ($on) { [int]$r.enabled -gt 0 -and [int]$r.enabled -eq $script:switchedOff } else { [int]$r.enabled -eq 0 -and @($r.names).Count -gt 0 })
    if (-not $on) { $script:switchedOff = @($r.names).Count }
    Write-Log "$tag : mod systems $state ($($r.enabled) of $($r.modSystems) enabled)$(if (-not $ok) { ': NOT as asked, sitting abandoned' })"
    return $ok
}

# One window with its retakes. $state 'on' or 'off' is checked at the end of the window ('' = no toggle). Returns the window, or $null.
function Measure-Window([string]$name, [string]$state, [int64]$loaded) {
    for ($try = 0; $try -le $Retakes; $try++) {
        $wt = $name + $(if ($try -gt 0) { "-retake$try" } else { '' })
        $affBefore = Get-GameAffinity
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $bridge 'focus-game.ps1') | Out-File -Append -LiteralPath (Join-Path $Out 'focus.txt')
        if (-not (Set-Speed 3 $wt)) { Write-Log "$wt : speed 3 not taken"; continue }
        $startStep = (Invoke-Bridge '{"op":"sim"}').frameIndex
        Save-Reply "$wt-start.json" (Invoke-Bridge "{`"op`":`"perf`",`"action`":`"start`",`"label`":`"$wt`"}")
        $steady = $true
        $t0 = Get-Date
        while (((Get-Date) - $t0).TotalSeconds -lt $WindowSec) {
            Start-Sleep -Seconds ([math]::Min(15, [math]::Max(1, $WindowSec - [int](((Get-Date) - $t0).TotalSeconds))))
            $s = Invoke-Bridge '{"op":"sim"}'
            if (-not $s.ok -or [math]::Abs([double]$s.speed - 3) -ge 0.01) { $steady = $false }
        }
        $r = Invoke-Bridge '{"op":"perf","action":"read"}'
        Save-Reply "$wt.json" $r
        $affAfter = Get-GameAffinity
        $why = @()
        $n = 0
        if (-not $r.ok -or $r.label -ne $wt) { $why += 'no window reply' }
        else {
            if ([double]$r.fps -gt 0) { $n = [double]$r.simFramesPerSecond / [double]$r.fps }
            if ([double]$r.seconds -lt 0.9 * $WindowSec -or [double]$r.seconds -gt 1.25 * $WindowSec) { $why += "ran $($r.seconds) s" }
            if ([math]::Abs([double]$r.simSpeed - 3) -ge 0.01) { $why += "speed $($r.simSpeed)" }
            if ([math]::Abs($n - $ExpectN) -gt $NTolerance) { $why += ("N {0:F2} (not pinned at {1})" -f $n, $ExpectN) }
        }
        if (-not $steady) { $why += 'the speed was not 3 the whole window' }
        if ($affBefore -ne $Affinity -or $affAfter -ne $Affinity) { $why += ('affinity {0:X} / {1:X}' -f $affBefore, $affAfter) }
        if ($state) {
            $sys = Invoke-Bridge '{"op":"perf","action":"modSystems"}'   # no "enabled": reads only
            if (-not $sys.ok -or ($state -eq 'off') -ne ([int]$sys.enabled -eq 0)) { $why += "mod systems not $state ($($sys.enabled) enabled)" }
        }
        if ($why.Count -gt 0) { Write-Log "$wt : INVALID ($($why -join '; '))"; continue }
        $msStep = [double]$r.meanMs / $n
        $step = if ($startStep) { [int64]$startStep - $loaded } else { -1 }
        Write-Log ("{0} : step +{1}, mean {2:F1} ms, N {3:F2}, {4:F2} ms per step" -f $wt, $step, [double]$r.meanMs, $n, $msStep)
        return [pscustomobject]@{ window = $wt; state = $state; step = $step; meanMs = [double]$r.meanMs; n = [math]::Round($n, 3); msPerStep = [math]::Round($msStep, 3); seconds = [double]$r.seconds }
    }
    Write-Log "$name : no valid take"
    return $null
}

# One sitting: start on the playset, check the build (first READY) and the mod set, load, autosave off, prove the mod in or out, settle,
# the windows. Returns the blocks (toggle) or the valid windows (launch), or $null ($script:refusal set when the run must not count at all).
function Measure-Sitting([string]$tag, [bool]$modIn, [int]$index) {
    $playset = if ($modIn) { $PlaysetIn } else { $PlaysetOut }
    if (-not (Set-PinnedPreference)) { $script:refusal = 'Settings.coc has no autoSaveCount line to put the preference after'; return $null }
    Write-Log "$tag : start on playset '$playset'"
    # Before the call: start-game can switch the playset and still fail (exit 4, 5, 6); the restore in finally must know.
    $script:lastPlayset = $playset
    $startExit = Start-OurGame "perf budget $tag" $playset "$tag-start.txt"
    if ($startExit -ne 0) { Write-Log "$tag : start-game exit $startExit"; return $null }
    if (-not $script:gamePid) { Write-Log "$tag : no single Cities2 started by this run is found"; return $null }
    # The measured game's start. A playset switch boots the old set first (mod in) and quits it: that boot writes the mod log too.
    $game = Get-Process -Id $script:gamePid -ErrorAction SilentlyContinue
    $gameStart = if ($game) { $game.StartTime } else { $null }
    Write-Log "$tag : measured game pid $($script:gamePid), started $gameStart"
    if (-not $script:buildChecked) {
        $dc = Invoke-DeployCheck "$tag-deploy-check.txt"
        Write-Log "$tag : deploy-check exit $($dc.code): $($dc.summary)"
        if ($dc.code -ne 0) { $script:refusal = "deploy-check after the first start is not ALL PASS: $($dc.summary)"; return $null }
        if ($dc.stamp -ne $script:build.stamp -or $dc.commit -ne $script:build.commit) {
            $script:refusal = "the running build ($($dc.stamp), $($dc.commit)) is not the one checked before the start ($($script:build.stamp), $($script:build.commit))"
            return $null
        }
        $script:buildChecked = $true
    }
    $set = Get-ModSet
    Save-Reply "$tag-modset.json" $set
    if (-not $script:refSet) {
        if ($set.names -notcontains 'SkiResortMod' -or $set.enabled -lt 1) { $script:refusal = "the first in sitting did not load SkiResortMod ($($set.names -join ', '))"; return $null }
        $script:refSet = $set
    } else {
        $why = Test-ModSet $set $modIn
        if ($why) { $script:refusal = "$tag : the mod set is not the in set$(if (-not $modIn) { ' minus the ski mod' }): $why"; return $null }
    }
    # The game lists only one of several byte-identical saves: take the first copy it lists, and keep to it in the later sittings.
    foreach ($name in $script:loadNames) {
        Write-Log "$tag : load '$name' (a byte copy of '$Save')"
        $loadOut = @(& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $bridge 'load-save.ps1') -Name $name)
        $loadExit = $LASTEXITCODE
        $loadOut | Out-File -Append -LiteralPath (Join-Path $Out "$tag-load.txt")
        if ($loadExit -eq 0) { $script:loadName = $name; $script:loadNames = @($name); break }
        Write-Log "$tag : load-save exit $loadExit$(if (($loadOut -join ' ') -match 'no save ') { ' (the game does not list this copy)' })"
        if (($loadOut -join ' ') -notmatch 'no save ') { break }
    }
    if ($loadExit -ne 0) { return $null }
    Save-Reply "$tag-pre.json" (Invoke-BridgeJs '(async()=>await __dclearPopups())()' 90)
    # Autosave off for this run of the game, checked: an autosave of the test city would prune the player's real autosaves.
    $as = Invoke-Bridge '{"op":"autosave","on":false}'
    Save-Reply "$tag-pre.json" $as
    if (-not $as.ok -or $as.enabled -ne $false) { Write-Log "$tag : autosave not confirmed off ($($as.error)); sitting abandoned"; Stop-Game $tag; return $null }
    $diag = Invoke-Bridge '{"op":"modsetting","name":"DiagnosticMeasurements","value":false}'
    Save-Reply "$tag-pre.json" $diag
    if ($modIn -and -not $diag.ok) { Write-Log "$tag : the mod does not answer ($($diag.error)): not a mod-in sitting"; return $null }
    if (-not $modIn -and ($diag.ok -or "$($diag.error)" -notmatch 'is not loaded')) {
        Write-Log "$tag : the mod is loaded (or the bridge did not say it is not): not a mod-out sitting ($($diag.error))"
        return $null
    }
    if ($modIn -and $null -eq $script:diagBefore) { $script:diagBefore = [bool]$diag.before }
    Save-Reply "$tag-pre.json" (Invoke-Bridge $Camera)
    if (-not (Set-Speed 3 $tag)) { Write-Log "$tag : speed 3 not taken"; return $null }
    $loaded = (Invoke-Bridge '{"op":"sim"}').frameIndex
    if (-not $loaded) { Write-Log "$tag : the simulation step cannot be read"; return $null }
    Write-Log "$tag : settle to step +$SettleSteps after the load"
    if (-not (Wait-SimStep ([int64]$loaded + $SettleSteps) $tag)) { return $null }

    $measured = @()
    if ($Method -eq 'toggle') {
        $state = 'on'
        for ($b = 0; $b -lt $Blocks; $b++) {
            $layout = Get-BlockLayout $index $b
            $win = @()
            for ($w = 0; $w -lt $layout.Count; $w++) {
                if ($layout[$w] -ne $state) {
                    $state = $layout[$w]
                    if (-not (Set-ModSystems $state $tag)) { return $null }
                    Start-Sleep -Seconds $SwitchSec
                }
                $one = Measure-Window "$tag-b$($b + 1)w$($w + 1)-$state" $state ([int64]$loaded)
                if (-not $one) { return $null }
                $win += $one
            }
            $cost = Get-BlockCost $win
            if ($null -eq $cost) { Write-Log "$tag : block $($b + 1) is not two windows of each state"; return $null }
            Write-Log ("{0} block {1}: systems on - off {2:+0.00;-0.00} ms per step" -f $tag, ($b + 1), $cost)
            $measured += [pscustomobject]@{ block = "$tag-b$($b + 1)"; layout = ($layout -join ','); costMsPerStep = [math]::Round($cost, 3); windows = $win }
        }
        if ($state -eq 'off' -and -not (Set-ModSystems 'on' $tag)) { return $null }
    } else {
        for ($w = 1; $w -le $Windows; $w++) {
            if (-not (Wait-SimStep ([int64]$loaded + $SettleSteps + ($w - 1) * $StrideSteps) $tag)) { return $null }
            $one = Measure-Window "$tag-w$w" '' ([int64]$loaded)
            if (-not $one) { return $null }
            $measured += $one
        }
    }
    # Diagnostics as it was (the op applies the setting for this run; whether the game writes it to the mod's settings file is unverified)
    if ($modIn -and $script:diagBefore) { Save-Reply "$tag-post.json" (Invoke-Bridge '{"op":"modsetting","name":"DiagnosticMeasurements","value":true}') }
    foreach ($f in @('Logs\SkiResortMod.Mod.log', 'Logs\Modding.log', 'Player.log')) {
        $src = Join-Path $userData $f
        if (Test-Path $src) { Copy-Item -LiteralPath $src -Destination (Join-Path $Out ("$tag-" + (Split-Path $f -Leaf))) }
    }
    # The mod's own log is written only when the mod loads: a second proof of in / out.
    $modLog = Join-Path $userData 'Logs\SkiResortMod.Mod.log'
    $logTime = if (Test-Path $modLog) { (Get-Item $modLog).LastWriteTime } else { $null }
    $why = Test-ModLogProof $gameStart $logTime $modIn
    if ($why) { Write-Log "$tag : $why"; return $null }
    return , $measured
}

# The mod-log proof: the log is written after the measured game's start exactly when the mod is in. '' when it holds, else the reason.
function Test-ModLogProof($gameStart, $logTime, [bool]$modIn) {
    if ($null -eq $gameStart) { return 'the measured game start time is not known: no mod-log proof' }
    $wrote = ($null -ne $logTime) -and ($logTime -gt $gameStart)
    if ($wrote -eq $modIn) { return '' }
    return "SkiResortMod.Mod.log $(if ($wrote) { 'was' } else { 'was not' }) written after the measured game started ($gameStart; log $logTime)"
}

# The playset to put back at the end, or '': the original when the active one (world.ps1, read from the files) differs from it. When
# the active one cannot be read, the last playset a start asked for decides.
function Get-PlaysetToRestore([string]$original, [string]$lastStarted, [string]$activeNow) {
    if (-not $original) { return '' }
    if ($activeNow) {
        if ($activeNow -ne $original) { return $original }
        return ''
    }
    if ($lastStarted -and $lastStarted -ne $original) { return $original }
    return ''
}

# The active playset as world.ps1 reads it ('' when it cannot be read).
function Get-ActivePlayset {
    $raw = (& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'world.ps1') -World Status -Json) -join ''
    try { return "$(($raw | ConvertFrom-Json).playset)" } catch { return '' }
}

# Save files (*.cok) written after $since: the game's Saves folder and the Steam Cloud folder of the game (app 949230).
function Get-NewSaves([datetime]$since) {
    $roots = @(Join-Path $userData 'Saves')
    $steam = Join-Path ${env:ProgramFiles(x86)} 'Steam\userdata'
    if (Test-Path $steam) { $roots += @(Get-ChildItem -LiteralPath $steam -Directory -ErrorAction SilentlyContinue | ForEach-Object { Join-Path $_.FullName '949230\remote' }) }
    $found = @()
    foreach ($root in $roots) {
        if (-not (Test-Path $root)) { continue }
        $found += @(Get-ChildItem -LiteralPath $root -Recurse -File -Filter '*.cok' -ErrorAction SilentlyContinue |
            Where-Object { $_.LastWriteTime -gt $since } | ForEach-Object { "$($_.Name) ($($_.LastWriteTime.ToString('s')))" })
    }
    return , $found
}

if ($SelfTest) {
    $fails = 0
    function Test-Case([string]$name, [bool]$ok) { if ($ok) { Write-Output "PASS  $name" } else { Write-Output "FAIL  $name"; $script:fails++ } }
    function Test-Verdict([string]$name, [string]$how, $diffs, [string]$want) {
        $v = Get-MethodVerdict $how $diffs
        Test-Case "verdict: $name -> $want" ($v.verdict -eq $want)
        Write-Output "      $(Format-Verdict $how $v)"
    }
    $WindowSd = 0.40; $LaunchSd = 0.65; $BaselineMs = 0.13
    # Planted, toggle
    Test-Verdict 'toggle, the baseline cost with normal noise' 'toggle' @(0.4, -0.3, 0.5, 0.0) 'PASS'
    Test-Verdict 'toggle, the same blocks with 1.5 ms added' 'toggle' @(1.9, 1.2, 2.0, 1.5) 'FAIL'
    Test-Verdict 'toggle, 0.7 ms: between the bounds' 'toggle' @(1.0, 0.4, 0.9, 0.5) 'NO MEASUREMENT'
    Test-Verdict 'toggle, a small mean out of wild blocks' 'toggle' @(2.0, -1.8, 1.5, -1.4) 'NO MEASUREMENT'
    Test-Verdict 'toggle, wild blocks that are all far over the limit' 'toggle' @(4.0, 6.0, 5.0, 7.0) 'FAIL'
    Test-Verdict 'toggle, a gain far beyond the noise' 'toggle' @(-1.5, -1.2, -1.4, -1.6) 'NO MEASUREMENT'
    Test-Verdict 'toggle, two blocks are too few' 'toggle' @(0.1, 0.1) 'NO MEASUREMENT'
    # Recorded launch runs of the 2.0 ms gate (in minus out per pair): none can carry a verdict alone, pooled they do
    Test-Verdict 'recorded run A, one pair' 'launch' @(2.17) 'NO MEASUREMENT'
    Test-Verdict 'recorded run B' 'launch' @(1.70, 2.33) 'NO MEASUREMENT'
    Test-Verdict 'recorded run C' 'launch' @(3.33, 1.93) 'NO MEASUREMENT'
    Test-Verdict 'recorded runs A to C pooled' 'launch' @(2.17, 1.70, 2.33, 3.33, 1.93) 'FAIL'
    Test-Case 'verdict: exit codes' ((Get-VerdictExit 'PASS') -eq 0 -and (Get-VerdictExit 'FAIL') -eq 1 -and (Get-VerdictExit 'NO MEASUREMENT') -eq 3)
    # Blocks
    $drift = { param($layout, $cost) $i = 0; $layout | ForEach-Object { [pscustomobject]@{ state = $_; msPerStep = 33.0 - 0.5 * $i + $(if ($_ -eq 'on') { $cost } else { 0 }) }; $i++ } }
    Test-Case 'block: both layouts cancel a linear drift' ([math]::Abs((Get-BlockCost (& $drift (Get-BlockLayout 0 0) 0.3)) - 0.3) -lt 1e-9 -and [math]::Abs((Get-BlockCost (& $drift (Get-BlockLayout 0 1) 0.3)) - 0.3) -lt 1e-9)
    Test-Case 'block: the layouts alternate over blocks and sittings' ((Get-BlockLayout 0 0)[0] -eq 'on' -and (Get-BlockLayout 0 1)[0] -eq 'off' -and (Get-BlockLayout 1 0)[0] -eq 'off' -and (Get-BlockLayout 1 1)[0] -eq 'on')
    Test-Case 'block: three windows give no cost' ($null -eq (Get-BlockCost @(& $drift @('on', 'off', 'off') 0.3)))
    $toggleJson = '{"blocks":[{"costMsPerStep":0.1},{"costMsPerStep":0.3}]}' | ConvertFrom-Json
    $launchJson = '{"sittings":[{"sitting":"in1","msPerStep":36},{"sitting":"in2","msPerStep":37},{"sitting":"out1","msPerStep":34},{"sitting":"out2","msPerStep":34.5}]}' | ConvertFrom-Json
    Test-Case 'replay: the blocks of a toggle result' (((Get-ResultDiffs $toggleJson) -join ' ') -eq '0.1 0.3')
    Test-Case 'replay: the pairs of a launch result' (((Get-ResultDiffs $launchJson) -join ' ') -eq '2 2.5')
    $base = 'MSR Base Test'; $noSki = 'SRM Test MSR Base Test no ski'
    Test-Case 'restore: a switch to the out set that failed after it took (start-game exit 5)' ((Get-PlaysetToRestore $base $noSki $noSki) -eq $base)
    Test-Case 'restore: the switch took although the last start asked for the in set' ((Get-PlaysetToRestore $base $base $noSki) -eq $base)
    Test-Case 'restore: nothing when the original is active' ((Get-PlaysetToRestore $base $noSki $base) -eq '')
    Test-Case 'restore: active unreadable, the last start was the out set' ((Get-PlaysetToRestore $base $noSki '') -eq $base)
    Test-Case 'restore: active unreadable, the last start was the in set' ((Get-PlaysetToRestore $base $base '') -eq '')
    Test-Case 'restore: no original recorded' ((Get-PlaysetToRestore '' $noSki $noSki) -eq '')
    $script:refSet = [pscustomobject]@{ names = @('0Harmony', 'MoveIt', 'SkiResortMod', 'SkiTestBridge'); ui = @('MoveIt', 'SkiResortMod'); code = 4; enabled = 6 }
    Test-Case 'mod set: in equals the reference' ((Test-ModSet $script:refSet $true) -eq '')
    Test-Case 'mod set: out = in minus the ski mod (code -1, enabled -2)' ((Test-ModSet ([pscustomobject]@{ names = @('0Harmony', 'MoveIt', 'SkiTestBridge'); ui = @('MoveIt'); code = 3; enabled = 4 }) $false) -eq '')
    Test-Case 'mod set: an out set that also lost MoveIt is caught' ((Test-ModSet ([pscustomobject]@{ names = @('0Harmony', 'SkiTestBridge'); ui = @(); code = 2; enabled = 2 }) $false) -ne '')
    Test-Case 'mod set: an out set that still loads the ski mod is caught' ((Test-ModSet $script:refSet $false) -ne '')
    Test-Case 'mod set: no Modding.log names is caught' ((Test-ModSet ([pscustomobject]@{ names = @(); ui = @(); code = 3; enabled = 4 }) $false) -ne '')
    # The out1 case of the first real run: the switch boot (mod in) wrote the log at 03:34:32, the measured game started at 03:34:39.
    $measured = [datetime]'2026-12-19T03:34:39'
    Test-Case 'mod log: out sitting, written only by the switch boot before the measured start' ((Test-ModLogProof $measured ([datetime]'2026-12-19T03:34:32') $false) -eq '')
    Test-Case 'mod log: out sitting, written after the measured start is caught' ((Test-ModLogProof $measured ([datetime]'2026-12-19T03:35:10') $false) -ne '')
    Test-Case 'mod log: out sitting, no log at all' ((Test-ModLogProof $measured $null $false) -eq '')
    Test-Case 'mod log: in sitting, written after the measured start' ((Test-ModLogProof $measured ([datetime]'2026-12-19T03:35:10') $true) -eq '')
    Test-Case 'mod log: in sitting, written only before the measured start is caught' ((Test-ModLogProof $measured ([datetime]'2026-12-19T03:34:32') $true) -ne '')
    Test-Case 'mod log: no measured start time is caught' ((Test-ModLogProof $null ([datetime]'2026-12-19T03:35:10') $true) -ne '')
    # Same second as the start: the times keep fractions; a write 0.2 s after the start counts, an equal time does not.
    $startFrac = [datetime]'2026-12-19T03:34:39.500'
    Test-Case 'mod log: in sitting, written 0.2 s after the start in the same second' ((Test-ModLogProof $startFrac ([datetime]'2026-12-19T03:34:39.700') $true) -eq '')
    Test-Case 'mod log: out sitting, the switch boot wrote 0.2 s before the start in the same second' ((Test-ModLogProof $startFrac ([datetime]'2026-12-19T03:34:39.300') $false) -eq '')
    Test-Case 'mod log: a write at exactly the start time does not count as after it' ((Test-ModLogProof $startFrac $startFrac $true) -ne '')
    # Which game is ours, and what Stop-Game does
    $from = [datetime]'2026-12-19T03:33:40'; $to = [datetime]'2026-12-19T03:35:20'
    Test-Case 'our game: the one Cities2 started in the start-game window' ((Get-OurGamePid @([pscustomobject]@{ Id = 4242; StartTime = [datetime]'2026-12-19T03:34:39' }) $from $to) -eq 4242)
    Test-Case 'our game: a Cities2 started before the window is not ours' ($null -eq (Get-OurGamePid @([pscustomobject]@{ Id = 77; StartTime = [datetime]'2026-12-19T03:20:00' }) $from $to))
    Test-Case 'our game: two Cities2 processes, none claimed' ($null -eq (Get-OurGamePid @([pscustomobject]@{ Id = 4242; StartTime = [datetime]'2026-12-19T03:34:39' }, [pscustomobject]@{ Id = 77; StartTime = [datetime]'2026-12-19T03:34:50' }) $from $to))
    Test-Case 'stop: no game' ((Get-StopDecision @() 4242) -eq 'none')
    Test-Case 'stop: only our game runs, quit it' ((Get-StopDecision @(4242) 4242) -eq 'quit')
    Test-Case 'stop: another PID runs, leave it alone' ((Get-StopDecision @(77) 4242) -eq 'foreign')
    Test-Case 'stop: our game and another one, leave both' ((Get-StopDecision @(4242, 77) 4242) -eq 'foreign')
    Test-Case 'stop: a game runs but this run started none, leave it alone' ((Get-StopDecision @(77) $null) -eq 'foreign')
    Write-Output "perf-budget self-test: $(if ($fails -eq 0) { 'PASS' } else { "FAIL ($fails)" })"
    exit $(if ($fails -eq 0) { 0 } else { 1 })
}

# ---- checks before anything changes ----
New-Item -ItemType Directory -Force -Path $Out | Out-Null
if (Get-Process Cities2 -ErrorAction SilentlyContinue) { Write-Log 'REFUSED: Cities2 runs (this gate starts and quits the game itself)'; exit 2 }
$world = (& powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'world.ps1') -World Status -Json) -join ''
Set-Content -LiteralPath (Join-Path $Out 'world-before.json') -Value $world -Encoding utf8
try { $w = $world | ConvertFrom-Json } catch { $w = $null }
if (-not $w -or $w.world -ne 'PLAYER') {
    Write-Log "REFUSED: world.ps1 -World Status is not PLAYER ($(if ($w) { $w.line } else { $world })). Run tools\world.ps1 -World Player -Build dev first."
    exit 2
}
if (-not $w.playsetOk -or -not $w.bridge) {
    Write-Log "REFUSED: the active playset is not the PLAYER test set with the bridge ($($w.line)): the run could not put it back through the bridge"
    exit 2
}
if (-not (Test-Path $settings)) { Write-Log "REFUSED: no Settings.coc at the game's user data folder"; exit 2 }
Write-Log "world: $($w.line)"
$dc0 = Invoke-DeployCheck 'deploy-check-before.txt'
$bad = @($dc0.rows | Where-Object { $_.status -ne 'PASS' -and ($_.status -eq 'FAIL' -or $needsStart -notcontains $_.name) })
if ($bad.Count -gt 0 -or -not $dc0.stamp) {
    Write-Log "REFUSED: deploy-check: $(($bad | ForEach-Object { "$($_.status) $($_.name)" }) -join ', ')$(if (-not $dc0.stamp) { ' (no deployed stamp read)' }) (deploy-check-before.txt)"
    exit 2
}
$script:build = [pscustomobject]@{ stamp = $dc0.stamp; commit = $dc0.commit }
Write-Log "build under test: stamp $($dc0.stamp), commit $($dc0.commit) (deploy-check exit $($dc0.code), game closed: $(@($dc0.rows | Where-Object { $_.status -ne 'PASS' } | ForEach-Object { "$($_.status) $($_.name)" }) -join ', '))"
$originalPlayset = $w.playset
$copy = Invoke-CopySave @('--save', $Save)
if (-not $copy.ok) { Write-Log "REFUSED: no copy of '$Save': $($copy.error)"; exit 2 }
$script:loadName = $copy.name
$script:loadNames = @($copy.names)
Write-Log "save: '$Save' is only read; the run loads '$($copy.name)' ($(if ($copy.reused) { 'made by an earlier run' } else { 'new copy' }), sha256 $($copy.hash.Substring(0, 16)))"
$runStart = Get-Date

$claimFlag = Join-Path $Out 'starting.flag'   # up while start-game runs: a Cities2 first seen then is ours
$fullMask = [int64]([math]::Pow(2, [Environment]::ProcessorCount) - 1)
$backup = Join-Path $Out 'Settings.coc.backup'
Copy-Item -LiteralPath $settings -Destination $backup -ErrorAction Stop
$hashBefore = (Get-FileHash -LiteralPath $settings -Algorithm SHA256).Hash
$watcher = Start-Job -ArgumentList $Affinity, (Join-Path $Out 'affinity.log'), $claimFlag -ScriptBlock {
    param([int64]$mask, [string]$log, [string]$flag)
    $ours = @{}; $theirs = @{}
    while ($true) {
        foreach ($q in @(Get-Process Cities2 -ErrorAction SilentlyContinue)) {
            try {
                if (-not $ours.ContainsKey($q.Id) -and -not $theirs.ContainsKey($q.Id)) {
                    if (Test-Path -LiteralPath $flag) { $ours[$q.Id] = $true } else { $theirs[$q.Id] = $true; Add-Content -LiteralPath $log -Value "$(Get-Date -Format 'HH:mm:ss') pid $($q.Id) not started by this run: left alone" }
                }
                if ($theirs.ContainsKey($q.Id)) { continue }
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
$script:refusal = ''
$script:buildChecked = $false
$script:refSet = $null
$script:diagBefore = $null
$script:lastPlayset = $originalPlayset
$script:gamePid = $null
$script:foreignGame = $false
$script:switchedOff = 0
$result = [ordered]@{
    build = "stamp $($dc0.stamp), commit $($dc0.commit)"; note = $Note; save = $Save; loaded = $script:loadName; method = $Method; order = ($sittings -join ',')
    baselineMsPerStep = $BaselineMs; windowSd = $WindowSd; launchSd = $LaunchSd
    affinity = ('0x{0:X}' -f $Affinity); world = $w.line; playsetBefore = $originalPlayset
}
try {
    $ins = @(); $outs = @(); $blockRows = @(); $all = $true
    for ($i = 0; $i -lt $sittings.Count -and $all; $i++) {
        $modIn = $sittings[$i] -eq 'in'
        $k = if ($modIn) { $ins.Count + 1 } else { $outs.Count + 1 }
        $tag = "$($sittings[$i])$k"
        $win = Measure-Sitting $tag $modIn $i
        Stop-Game $tag
        if ($script:foreignGame -or -not $win) { $all = $false; break }
        if ($Method -eq 'toggle') { $blockRows += @($win); $ins += $tag; continue }
        $entry = [pscustomobject]@{ sitting = $tag; msPerStep = [math]::Round(($win | Measure-Object -Property msPerStep -Average).Average, 3); windows = $win }
        if ($modIn) { $ins += $entry } else { $outs += $entry }
    }
    if ($script:foreignGame) {
        $exit = 3
        $result.foreignGame = $true
        Write-Log 'perf-budget: abandoned: a Cities2 this run did not start runs (left alone)'
    } elseif ($script:refusal) {
        $exit = 2
        $result.verdict = 'REFUSED'
        $result.refusal = $script:refusal
        Write-Log "perf-budget: REFUSED: $($script:refusal)"
    } elseif ($all) {
        if ($Method -eq 'toggle') { $result.blocks = $blockRows } else { $result.sittings = @($ins) + @($outs) }
        $diffs = Get-ResultDiffs ([pscustomobject]$result)
        $v = Get-MethodVerdict $Method $diffs
        $result.differencesMsPerStep = @($diffs | ForEach-Object { [math]::Round($_, 3) })
        $result.costMsPerStep = $v.cost; $result.limitMsPerStep = $v.limit; $result.judged = $v
        $result.verdict = $v.verdict
        $exit = Get-VerdictExit $v.verdict
        Write-Log "differences: $(($diffs | ForEach-Object { '{0:+0.00;-0.00}' -f $_ }) -join ' ') ms per step"
        Write-Log "perf-budget: $(Format-Verdict $Method $v) | build $($result.build)"
    }
    if ($exit -eq 3) { $result.verdict = 'NO MEASUREMENT'; Write-Log 'perf-budget: NO MEASUREMENT (see the lines above); not a verdict' }
} finally {
    if (Get-Process Cities2 -ErrorAction SilentlyContinue) { Stop-Game 'cleanup' }
    $activeNow = Get-ActivePlayset
    $restoreTo = Get-PlaysetToRestore $originalPlayset $script:lastPlayset $activeNow
    $result.playsetAfterRun = $activeNow
    if ($restoreTo -and $script:foreignGame) {
        $result.playsetRestored = $false
        Write-Log "playset NOT restored: a Cities2 this run did not start runs; pick '$restoreTo' by hand after you quit it"
        Write-Log "that game may have started with the run's Performance preference (Simulation speed): check Options after you quit it"
    } elseif ($restoreTo) {
        Write-Log "back to playset '$restoreTo' (active before the run; now '$activeNow'; the game boots into the last active one)"
        $restoreExit = Start-OurGame 'perf budget restore playset' $restoreTo 'restore-start.txt'
        Stop-Game 'restore'
        $after = Get-ActivePlayset
        $result.playsetRestored = ($after -eq $restoreTo)
        Write-Log "playset after the restore: '$after' (start-game exit $restoreExit)$(if ($after -ne $restoreTo) { ": pick '$restoreTo' by hand" })"
    } else {
        $result.playsetRestored = $true
    }
    $result.diagnosticsBefore = $script:diagBefore
    Stop-Job $watcher -ErrorAction SilentlyContinue
    Remove-Job $watcher -Force -ErrorAction SilentlyContinue
    Copy-Item -LiteralPath $backup -Destination $settings -Force
    $hashAfter = (Get-FileHash -LiteralPath $settings -Algorithm SHA256).Hash
    $result.settingsRestored = ($hashAfter -eq $hashBefore)
    Write-Log "Settings.coc restored: $(if ($hashAfter -eq $hashBefore) { 'byte-identical' } else { 'HASH DIFFERS, check it' })"
    $same = Invoke-CopySave @('--save', $Save, '--check', $copy.hash)
    $result.originalSaveUnchanged = [bool]($same.ok -and $same.same)
    Write-Log "save '$Save': $(if ($result.originalSaveUnchanged) { 'unchanged (same sha256)' } else { "NOT CONFIRMED UNCHANGED ($($same.error))" })"
    $newSaves = Get-NewSaves $runStart
    $result.newSaveFiles = $newSaves
    if ($newSaves.Count -gt 0) { Write-Log "NEW SAVE FILE(S) during the run (an autosave?): $($newSaves -join ', ')" } else { Write-Log 'no save file was written during the run' }
    $result | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $Out 'result.json') -Encoding utf8
    Write-Log "evidence: $Out"
}
exit $exit
