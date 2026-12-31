# perf-budget.ps1: the release perf gate. What the mod costs per simulation step on the 1M-citizen test city, against the noise of the method.
# -Method toggle (default): the mod's systems on and off every 1024 simulation steps (about 32 s) inside one running game, in pairs of random order.
# -Method launch: mod in against mod out (another playset), one game start each. It also sees what a toggle cannot, but launches differ.
# Needs a PLAYER world with the build under test, deploy-check clean, game closed. It starts and quits the game and restores what it sets.
# Exit 0 PASS, 1 FAIL, 2 refused, 3 no valid measurement (a take failed, a pathfinding backlog, too much noise, or too near the limit).
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File tools\perf-budget.ps1 [-Method launch] [-WhatIf | -SelfTest | -Replay <run folders>]
# Method, noise, limits and evidence: tools/testbridge/ref/measuring.md "Perf budget gate".
param(
    [string]$Save = 'SRM Huge City Test Case',   # only read: the run loads a byte copy of it
    [ValidateSet('toggle', 'launch')][string]$Method = 'toggle',
    [string]$PlaysetIn = 'MSR Base Test',
    [string]$PlaysetOut = 'SRM Test MSR Base Test no ski',
    [string]$Order,                      # sittings; default in,in (toggle) or in,out,out,in (launch: the k-th in and the k-th out are a pair)
    [int]$Pairs = 20,                    # toggle: valid on/off pairs per sitting (up to half as many again are run to get them)
    [int]$HalfSteps = 1024,              # toggle: simulation steps per half; a power of two holds whole rounds of the game's systems
    [int]$GuardSteps = 256,              # toggle: the first steps of every half, on or off, are counted apart (the mod catches up there)
    [int]$Windows = 2,                   # launch: windows per sitting
    [double]$BaselineMs = 0.13,          # ms per step the released mod is known to cost
    [double]$PairSd = 1.5,               # expected noise, ms per step: one on/off pair. It sets the limit; the verdict uses the noise of the run
    [double]$LaunchSd = 0.65,            # expected noise, ms per step: one game start against another
    [int64]$Affinity = 0x55,
    [int]$SettleSteps = 9400,            # simulation steps from the load to the first window (the cost per step falls until then)
    [int]$StrideSteps = 4000,            # launch: steps from one window start to the next, the same in every sitting
    [int]$WindowSec = 120,               # launch
    [int]$Retakes = 2,                   # launch: extra tries per window
    [double]$MinN = 5.9,                 # steps per frame, 6 at speed 3 with the preference pinned; a pair under it is dropped as a whole
    [int]$Restarts = 2,                  # toggle: new starts of the game per sitting when the path workers are behind from the beginning
    [int]$PollSec = 20,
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

$mirrored = $Method -eq 'toggle' -and $sittings.Count % 2 -eq 0   # sittings in couples over the same steps, on and off swapped in the second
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

# Launch: the in - out differences against the baseline and the expected SD of one difference; two or three pairs cannot show their own noise.
# Limit = baseline + 2 margins, one margin = 1.645 standard errors of the $planned pairs. PASS: the whole 95 % bound is under the limit. FAIL: it is over it.
function Get-Verdict($diffs, [double]$sdOne, [double]$baseline, [int]$minCount, [int]$planned = 0) {
    $d = @($diffs | ForEach-Object { [double]$_ })
    $n = $d.Count
    $v = [ordered]@{ verdict = 'NO MEASUREMENT'; why = ''; count = $n; cost = $null; margin = $null; limit = $null; passAt = $null; failOver = $null; spread = $null; spreadMax = $null }
    if ($n -lt $minCount) { $v.why = "$n valid differences, at least $minCount needed"; return [pscustomobject]$v }
    $s = Get-MeanSpread $d
    $cost = $s.mean; $spread = $s.sd
    $df = [math]::Min($n - 1, $spreadFactor.Count) - 1
    $margin = $z95 * $sdOne / [math]::Sqrt($n)
    $limit = $baseline + 2 * $z95 * $sdOne / [math]::Sqrt([math]::Max($n, $planned))
    $spreadMax = $sdOne * $spreadFactor[$df]
    $v.cost = [math]::Round($cost, 3); $v.margin = [math]::Round($margin, 3); $v.limit = [math]::Round($limit, 3)
    $v.passAt = [math]::Round($limit - $margin, 3); $v.failOver = [math]::Round($limit + $margin, 3)
    $v.spread = [math]::Round($spread, 3); $v.spreadMax = [math]::Round($spreadMax, 3)
    if ($spread -gt $spreadMax) {
        if ($cost - (Get-T95 ($n - 1)) * $spread / [math]::Sqrt($n) -gt $limit) { $v.verdict = 'FAIL'; $v.why = 'noisy, and over the limit even with the noise it showed' }
        else { $v.why = 'the noise is too high: the differences spread more than this method does' }
    } elseif ($cost -lt $baseline - 3 * $margin) { $v.why = 'the mod reads as a gain far beyond the noise: something else changed between the windows' }
    elseif ($cost -le $limit - $margin) { $v.verdict = 'PASS'; $v.why = 'under the limit with 95 % confidence' }
    elseif ($cost -gt $limit + $margin) { $v.verdict = 'FAIL'; $v.why = 'over the limit with 95 % confidence' }
    else { $v.why = 'too near the limit to tell' }
    return [pscustomobject]$v
}
function Get-MeanSpread($values) {
    $d = @($values | ForEach-Object { [double]$_ })
    if ($d.Count -eq 0) { return [pscustomobject]@{ mean = 0.0; sd = 0.0; se = 0.0; n = 0 } }
    $mean = ($d | Measure-Object -Average).Average
    $sum = 0.0
    foreach ($x in $d) { $sum += ($x - $mean) * ($x - $mean) }
    $sd = if ($d.Count -gt 1) { [math]::Sqrt($sum / ($d.Count - 1)) } else { 0.0 }
    return [pscustomobject]@{ mean = $mean; sd = $sd; se = $sd / [math]::Sqrt($d.Count); n = $d.Count }
}
function Get-T95([int]$df) { if ($df -lt 1) { return [double]::PositiveInfinity } elseif ($df -le $t95.Count) { return $t95[$df - 1] } else { return $z95 + 1.6 / $df } }

# Toggle: the pairs judge themselves. The limit is fixed before the run by the expected noise and the planned count, so a noisy run or dropped
# pairs never raise it; the 95 % bounds around the cost come from the spread of the pairs that were measured.
# $all: every pair at full speed, the dropped ones too. They can take a PASS away, not give one.
# Mirrored sittings (rows with a couple) run the same steps with on and off swapped: the k-th pairs of a couple count as one, their mean, so
# a slow moment of the city cancels. The limit stays the one of the planned pairs.
function Get-MirrorMeans($rows) {
    $means = @()
    foreach ($g in @($rows | Group-Object { "$($_.couple)#$($_.pair)" })) {
        $two = @($g.Group)
        if ($two.Count -eq 2 -and [bool]$two[0].onFirst -ne [bool]$two[1].onFirst) { $means += ([double]$two[0].cost + [double]$two[1].cost) / 2 }
    }
    return , $means
}
function Get-PairVerdict($rows, [int]$planned) {
    $limit = $BaselineMs + 2 * $z95 * $PairSd / [math]::Sqrt([math]::Max(1, $planned))
    $all = @($rows | Where-Object { -not $_.offSpeed }); $kept = @($all | Where-Object { -not $_.lowN })
    $v = [ordered]@{ verdict = 'NO MEASUREMENT'; why = ''; count = $kept.Count; planned = $planned; dropped = @($rows).Count - $kept.Count; cost = $null; margin = $null; limit = [math]::Round($limit, 3); spread = $null
        allPairsCost = $null; nOnMinusOff = $null }
    $need = [math]::Max(8, [math]::Ceiling(0.75 * $planned))
    $costs = @($kept | ForEach-Object { [double]$_.cost }); $unit = 'valid pairs'; $of = $planned
    if (@($rows | Where-Object { $_.couple }).Count) { $costs = @(Get-MirrorMeans $kept | ForEach-Object { $_ }); $unit = 'mirrored pairs'; $of = $planned / 2; $need = [math]::Max(8, [math]::Ceiling(0.75 * $of)); $v.count = $costs.Count }
    if ($all.Count -gt 1) {
        $a = Get-MeanSpread @($all | ForEach-Object { $_.cost }); $dn = Get-MeanSpread @($all | ForEach-Object { $_.nOn - $_.nOff })
        $tAll = Get-T95 ($all.Count - 1)
        $v.allPairsCost = [math]::Round($a.mean, 3); $v.nOnMinusOff = [math]::Round($dn.mean, 3)
    }
    if ($costs.Count -lt $need) { $v.why = "$($costs.Count) $unit, at least $need of $of needed (dropped: fewer than $MinN steps per frame, or not at speed 3)"; return [pscustomobject]$v }
    $s = Get-MeanSpread $costs
    $margin = (Get-T95 ($costs.Count - 1)) * $s.se
    $v.cost = [math]::Round($s.mean, 3); $v.spread = [math]::Round($s.sd, 3); $v.margin = [math]::Round($margin, 3)
    if ($s.mean - $margin -gt $limit) { $v.verdict = 'FAIL'; $v.why = 'over the limit with 95 % confidence' }
    elseif ($s.mean + 2 * $margin -lt 0) { $v.why = 'the mod reads as a gain far beyond the noise: the pairs are not a fair comparison' }
    elseif ($s.mean + $margin -gt $limit) { $v.why = 'the 95 % bounds reach over the limit: too much noise, or too near the limit to tell' }
    elseif ($dn.mean + $tAll * $dn.se -lt -0.02) { $v.why = 'fewer steps per frame with the mod on: the mod loads the pathfinding, which the cost per step of the valid pairs does not show' }
    elseif ($a.mean - $tAll * $a.se -gt $limit) { $v.why = 'the valid pairs pass, but with the dropped ones the cost is over the limit' }
    else { $v.verdict = 'PASS'; $v.why = 'under the limit with 95 % confidence' }
    return [pscustomobject]$v
}
function Get-LaunchVerdict($diffs, [int]$planned) { return Get-Verdict $diffs ($LaunchSd * [math]::Sqrt(2)) $BaselineMs 2 $planned }
function Get-VerdictExit([string]$verdict) { if ($verdict -eq 'PASS') { 0 } elseif ($verdict -eq 'FAIL') { 1 } else { 3 } }
function Format-Verdict([string]$how, $v) {
    if ($null -eq $v.cost) { return "$($v.verdict) | $how | $($v.why)" }
    if ($how -eq 'toggle') {
        return ('{0} | toggle | cost {1:+0.00;-0.00} +- {2:F2} ms per step over {3} pairs (spread {4:F2}, {5} dropped) | limit {6:F2} | {7}' -f $v.verdict, $v.cost, $v.margin, $v.count, $v.spread, $v.dropped, $v.limit, $v.why)
    }
    return ('{0} | {1} | cost {2:+0.00;-0.00} ms per step over {3} differences (spread {4:F2}, at most {5:F2}) | limit {6:F2}: PASS up to {7:F2}, FAIL over {8:F2} | {9}' -f
        $v.verdict, $how, $v.cost, $v.count, $v.spread, $v.spreadMax, $v.limit, $v.passAt, $v.failOver, $v.why)
}
# The halves of `perf abRead` as pairs. The steps per frame that decide on a pair are those of its two halves together, so the rule does not
# know which side was slow. cost: on minus off after the guard; early and late: the same for each part of it; guardMs: extra ms per on guard.
function Get-AbPairs($halves) {
    $rows = @()
    $h = @($halves)
    for ($k = 0; $k + 1 -lt $h.Count; $k += 2) {
        $on = if ($h[$k].on) { $h[$k] } else { $h[$k + 1] }
        $off = if ($h[$k].on) { $h[$k + 1] } else { $h[$k] }
        $onSteps = $on.earlySteps + $on.lateSteps; $offSteps = $off.earlySteps + $off.lateSteps
        $offSpeed = [bool]($on.offSpeed -or $off.offSpeed) -or $on.earlySteps -le 0 -or $on.lateSteps -le 0 -or $off.earlySteps -le 0 -or $off.lateSteps -le 0
        $row = [ordered]@{ pair = [int][math]::Floor($h[$k].half / 2); onFirst = [bool]$h[$k].on; offSpeed = $offSpeed; lowN = $false; cost = $null; n = 0.0; nOn = 0.0; nOff = 0.0
            onMs = $null; offMs = $null; early = $null; late = $null; guardMs = $null; minLead = $null; maxRequests = [math]::Max($on.maxRequests, $off.maxRequests) }
        $leads = @(@($on.minLead, $off.minLead) | Where-Object { $_ -ge 0 })
        $row.minLead = if ($leads.Count) { ($leads | Measure-Object -Minimum).Minimum } else { -1 }
        if (-not $offSpeed) {
            $row.n = [math]::Round(($onSteps + $offSteps) / ($on.frames + $off.frames), 3)
            $row.nOn = [math]::Round($onSteps / $on.frames, 3); $row.nOff = [math]::Round($offSteps / $off.frames, 3)
            $row.lowN = $row.n -lt $MinN
            $row.onMs = [math]::Round(($on.earlyMs + $on.lateMs) / $onSteps, 3); $row.offMs = [math]::Round(($off.earlyMs + $off.lateMs) / $offSteps, 3)
            $row.cost = [math]::Round($row.onMs - $row.offMs, 3)
            $row.early = [math]::Round($on.earlyMs / $on.earlySteps - $off.earlyMs / $off.earlySteps, 3)
            $row.late = [math]::Round($on.lateMs / $on.lateSteps - $off.lateMs / $off.lateSteps, 3)
            if ($on.guardSteps -gt 0 -and $off.guardSteps -gt 0) { $row.guardMs = [math]::Round($on.guardMs - $off.guardMs * $on.guardSteps / $off.guardSteps, 1) }
        }
        $rows += [pscustomobject]$row
    }
    return , $rows
}
# The k-th in sitting minus the k-th out sitting. A pair with a window under $MinN steps per frame, on whichever side, is no difference.
function Get-LaunchPairs($r) {
    $in = @($r.sittings | Where-Object { $_.sitting -like 'in*' }); $out = @($r.sittings | Where-Object { $_.sitting -like 'out*' })
    $d = @(); $low = @()
    for ($k = 0; $k -lt [math]::Min($in.Count, $out.Count); $k++) {
        $ns = @(@($in[$k].windows) + @($out[$k].windows) | Where-Object { $_ -and $_.n } | ForEach-Object { [double]$_.n })
        if ($ns.Count -and ($ns | Measure-Object -Minimum).Minimum -lt $MinN) { $low += "in$($k + 1) / out$($k + 1)"; continue }
        $d += [double]$in[$k].msPerStep - [double]$out[$k].msPerStep
    }
    return [pscustomobject]@{ diffs = $d; low = $low; planned = [math]::Min($in.Count, $out.Count) }
}

if ($Replay) {
    $all = @(); $hows = @(); $planned = 0
    foreach ($dir in @($Replay -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })) {
        $file = Join-Path $dir 'result.json'
        if (-not (Test-Path -LiteralPath $file)) { Write-Output "perf-budget: no result.json in $dir"; exit 2 }
        $r = Get-Content -Raw -LiteralPath $file | ConvertFrom-Json
        if ($r.method -eq 'toggle') {
            $how = 'toggle'
            if (-not $r.pairs) { Write-Output "$(Split-Path $dir -Leaf) (then: $($r.verdict)): toggle, no on/off pairs in result.json"; $hows += $how; continue }
            $rows = @($r.pairs); $n = [int]$r.pairsPlanned
            foreach ($row in $rows) { if ($row.couple) { $row.couple = "$($hows.Count + 1).$($row.couple)" } }
            $v = Get-PairVerdict $rows $n
        } else {
            $how = 'launch'
            $p = Get-LaunchPairs $r
            $rows = @($p.diffs); $n = $p.planned
            $v = Get-LaunchVerdict $rows $n
            if ($p.low.Count) { Write-Output "$(Split-Path $dir -Leaf): dropped, under $MinN steps per frame: $($p.low -join ', ')" }
        }
        $all += $rows; $hows += $how; $planned += $n
        Write-Output "$(Split-Path $dir -Leaf) (then: $($r.verdict)): $(Format-Verdict $how $v)"
    }
    if (@($hows | Select-Object -Unique).Count -gt 1) { Write-Output 'perf-budget: runs of two methods are not pooled'; exit 2 }
    if ($hows[0] -eq 'toggle' -and @($all | ForEach-Object { [bool]$_.couple } | Select-Object -Unique).Count -gt 1) { Write-Output 'perf-budget: mirrored and plain runs are not pooled'; exit 2 }
    if ($hows.Count -gt 1) {
        $v = if ($hows[0] -eq 'toggle') { Get-PairVerdict $all $planned } else { Get-LaunchVerdict $all $planned }
        Write-Output "pooled: $(Format-Verdict $hows[0] $v)"
    }
    if (-not $v) { exit 3 }
    exit (Get-VerdictExit $v.verdict)
}

if ($WhatIf) {
    @(
        "WOULD check: Cities2 not running; world.ps1 -World Status reads PLAYER, playset OK, bridge on; deploy-check.ps1 has no FAIL and no STALE but $($needsStart -join ' / ')"
        "WOULD back up $settings and set performancePreference SimulationSpeed (restored at the end)"
        "WOULD watch affinity 0x$('{0:X}' -f $Affinity) on Cities2"
        "WOULD load a byte copy of '$Save' (made with the game closed, kept for the next run; the original's hash is compared after)"
        "WOULD run the sittings $($sittings -join ' > ') (in = '$PlaysetIn', out = '$PlaysetOut'): settle $SettleSteps steps, then $(if ($Method -eq 'toggle') { "$Pairs pairs of 2 x $HalfSteps steps (guard $GuardSteps), the mod's systems switched on and off by the bridge" } else { "$Windows x $WindowSec s at the same steps in every sitting" }), speed 3"
        "WOULD after the first READY: deploy-check ALL PASS, the same stamp and commit; every sitting: autosave off (checked), the mod set against the first in sitting"
        "WOULD judge with $(if ($Method -eq 'toggle') { "limit $((Get-PairVerdict @() ($sittings.Count * $Pairs)).limit) ms per step, against the 95 % bounds of the measured pairs" } else { $p = Get-LaunchVerdict (@($BaselineMs) * $nIn) $nIn; if ($null -eq $p.limit) { $p.why } else { "limit $($p.limit) ms per step: PASS up to $($p.passAt), FAIL over $($p.failOver), between them no verdict" } }); output to $Out"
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

# The on/off alternation of one sitting. The bridge switches and times inside the game loop (TestBridgeSystem.PerfAb.cs); this only waits, keeps every
# frame (<tag>-ab.jsonl) and stops when $Pairs pairs are valid or half as many again were run. Returns all pairs, or $null when a step failed.
function Measure-Alternation([string]$tag, [int]$index) {
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $bridge 'focus-game.ps1') | Out-File -Append -LiteralPath (Join-Path $Out 'focus.txt')
    if (-not (Set-Speed 3 $tag)) { Write-Log "$tag : speed 3 not taken"; return $null }
    if ((Get-GameAffinity) -ne $Affinity) { Write-Log ('{0} : affinity {1:X}' -f $tag, (Get-GameAffinity)); return $null }
    $most = [int][math]::Ceiling(1.5 * $Pairs)
    $mirror = $mirrored -and $index % 2 -eq 1   # the second game of a couple: the same seed, on and off swapped
    if (-not $mirror) { $script:seed = [int]((Get-Date).ToString('MMddHHmm')) + $index }
    $seed = $script:seed
    $start = Invoke-Bridge "{`"op`":`"perf`",`"action`":`"abStart`",`"half`":$HalfSteps,`"guard`":$GuardSteps,`"pairs`":$most,`"seed`":$seed,`"mirror`":$($mirror.ToString().ToLower())}"
    Save-Reply "$tag-ab-start.json" $start
    if (-not $start.ok) { Write-Log "$tag : the alternation did not start ($($start.error))"; return $null }
    if ([bool]$start.mirror -ne $mirror) { Write-Log "$tag : this bridge has no mirrored order: build and deploy tools/testbridge"; return $null }
    Write-Log "$tag : on/off pairs of 2 x $HalfSteps steps, seed $seed$(if ($mirror) { ' mirrored' }), $($start.enabled) of $($start.modSystems) mod systems on"
    $halves = @(); $rows = @(); $failed = ''; $lastNew = Get-Date; $polls = 0
    while ($true) {
        Start-Sleep -Seconds $PollSec
        $polls++
        $r = Invoke-Bridge "{`"op`":`"perf`",`"action`":`"abRead`",`"from`":$($halves.Count)}"
        if (-not $r.ok -or $r.error) { $failed = "abRead: $($r.error)"; break }
        if (@($r.halves).Count -gt 0) {
            $lastNew = Get-Date
            foreach ($h in @($r.halves)) { Save-Reply "$tag-ab.jsonl" $h; $halves += ($h | Select-Object -Property * -ExcludeProperty ms, steps, lead) }
            $before = $rows.Count
            $rows = Get-AbPairs $halves
            for ($k = $before; $k -lt $rows.Count; $k++) {
                $p = $rows[$k]
                if ($p.offSpeed) { Write-Log "$tag pair $($k + 1): dropped, not at speed 3 the whole pair" }
                else {
                    Write-Log ('{0} pair {1}: on {2:F2}, off {3:F2}, cost {4:+0.00;-0.00} ms per step, N {5:F2}{6}' -f $tag, ($k + 1), $p.onMs, $p.offMs, $p.cost, $p.n,
                        $(if ($p.lowN) { " (on $($p.nOn), off $($p.nOff)): dropped; pathfinding lead down to $($p.minLead) of 48 steps, up to $($p.maxRequests) requests pending" } else { '' }))
                }
            }
        }
        if (Test-Behind $rows) { $script:behind = @($rows); $failed = 'the path workers are behind since the start of the game (no valid pair in the first 5)'; break }
        if ($r.finished -or @($rows | Where-Object { -not $_.offSpeed -and -not $_.lowN }).Count -ge $Pairs) { break }
        if (-not $r.running) { $failed = 'the alternation stopped by itself'; break }
        if (((Get-Date) - $lastNew).TotalSeconds -gt 300) { $failed = 'no half ended in 5 minutes'; break }
        if ((Get-GameAffinity) -ne $Affinity) { $failed = 'affinity {0:X}' -f (Get-GameAffinity); break }
        $s = Invoke-Bridge '{"op":"sim"}'
        if ($s.ok -and [math]::Abs([double]$s.speed - 3) -ge 0.01) { Write-Log "$tag : speed $($s.speed), set back to 3"; if (-not (Set-Speed 3 $tag)) { $failed = 'speed 3 not taken'; break } }
        if ($polls % 8 -eq 0) { & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $bridge 'focus-game.ps1') | Out-File -Append -LiteralPath (Join-Path $Out 'focus.txt') }
    }
    $stop = Invoke-Bridge '{"op":"perf","action":"abStop"}'
    $sys = Invoke-Bridge '{"op":"perf","action":"modSystems"}'   # no "enabled": reads only
    Save-Reply "$tag-ab-start.json" $sys
    if (-not $failed -and (-not $stop.ok -or -not $stop.on -or [int]$sys.enabled -ne [int]$start.enabled)) { $failed = "$($sys.enabled) mod systems on at the end, $($start.enabled) at the start" }
    if ($failed) { Write-Log "$tag : $failed; sitting abandoned"; return $null }
    return , $rows
}

# Whether a start of the game is one with the path workers behind: none of its first 5 pairs is valid, for the steps per frame. Such a start stays
# behind to its end, on both sides, and a good start has valid pairs at once; the cost of the pairs plays no part in this.
function Test-Behind($rows) {
    $first = @($rows | Select-Object -First 5)
    return $first.Count -eq 5 -and @($first | Where-Object { $_.offSpeed -or -not $_.lowN }).Count -eq 0
}

# What the pairs say beside the cost: the catch-up of the mod after a switch, steps per frame on each side, and a mean without the outermost pairs.
function Get-PairNotes($rows) {
    $kept = @($rows | Where-Object { -not $_.offSpeed -and -not $_.lowN })
    if ($kept.Count -lt 3) { return 'too few valid pairs for notes' }
    $sorted = @($kept | ForEach-Object { [double]$_.cost } | Sort-Object); $cutOff = [int][math]::Floor(0.1 * $sorted.Count)
    $trim = Get-MeanSpread @($sorted[$cutOff..($sorted.Count - 1 - $cutOff)])
    $lag = Get-MeanSpread @($kept | ForEach-Object { $_.early - $_.late })
    $guard = Get-MeanSpread @($kept | Where-Object { $null -ne $_.guardMs } | ForEach-Object { $_.guardMs })
    return ('without the outer 10 % of pairs {0:+0.00;-0.00}; first minus second part of a half {1:+0.00;-0.00} +- {2:F2} (above 0: the mod still catches up after the guard); in the guard {3:+0;-0} +- {4:F0} ms more with the mod on' -f
        $trim.mean, $lag.mean, ((Get-T95 ($lag.n - 1)) * $lag.se), $guard.mean, ((Get-T95 ($guard.n - 1)) * $guard.se))
}

# Launch: one window with its retakes. Few steps per frame are no reason for a retake (it would move the window to later steps): the window is
# kept with its N, and Get-LaunchPairs drops the pair. Returns the window, or $null.
function Measure-Window([string]$name, [int64]$loaded) {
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
            if ($n -le 0) { $why += 'no simulation steps' }
            if ([double]$r.seconds -lt 0.9 * $WindowSec -or [double]$r.seconds -gt 1.25 * $WindowSec) { $why += "ran $($r.seconds) s" }
            if ([math]::Abs([double]$r.simSpeed - 3) -ge 0.01) { $why += "speed $($r.simSpeed)" }
        }
        if (-not $steady) { $why += 'the speed was not 3 the whole window' }
        if ($affBefore -ne $Affinity -or $affAfter -ne $Affinity) { $why += ('affinity {0:X} / {1:X}' -f $affBefore, $affAfter) }
        if ($why.Count -gt 0) { Write-Log "$wt : INVALID ($($why -join '; '))"; continue }
        $msStep = [double]$r.meanMs / $n
        $step = if ($startStep) { [int64]$startStep - $loaded } else { -1 }
        Write-Log ("{0} : step +{1}, mean {2:F1} ms, N {3:F2}, {4:F2} ms per step{5}" -f $wt, $step, [double]$r.meanMs, $n, $msStep,
            $(if ($n -lt $MinN) { "; under $MinN, its pair will be dropped (pathfinding lead down to $($r.minLead) of 48 steps, short in $($r.shortLeadFrames) of $($r.frames) frames)" } else { '' }))
        return [pscustomobject]@{ window = $wt; step = $step; meanMs = [double]$r.meanMs; n = [math]::Round($n, 3); msPerStep = [math]::Round($msStep, 3); seconds = [double]$r.seconds }
    }
    Write-Log "$name : no valid take"
    return $null
}

# One sitting: start on the playset, check the build (first READY) and the mod set, load, autosave off, prove the mod in or out, settle,
# the measurement. Returns the pairs (toggle) or the valid windows (launch), or $null ($script:refusal set when the run must not count at all).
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
    if ($Method -eq 'toggle') {
        $can = Invoke-Bridge '{"op":"perf","action":"abRead"}'
        if (-not $can.ok) { $script:refusal = "the test bridge in the game has no on/off alternation ($($can.error)): build and deploy tools/testbridge"; return $null }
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
        if ($loadExit -eq 0) { $result.loaded = $name; $script:loadNames = @($name); break }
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
        $measured = Measure-Alternation $tag $index
        if ($null -eq $measured) { return $null }
    } else {
        for ($w = 1; $w -le $Windows; $w++) {
            if (-not (Wait-SimStep ([int64]$loaded + $SettleSteps + ($w - 1) * $StrideSteps) $tag)) { return $null }
            $one = Measure-Window "$tag-w$w" ([int64]$loaded)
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
    function Test-Launch([string]$name, $diffs, [string]$want) {
        $v = Get-LaunchVerdict $diffs @($diffs).Count
        Test-Case "launch verdict: $name -> $want" ($v.verdict -eq $want)
        Write-Output "      $(Format-Verdict 'launch' $v)"
    }
    function Test-Pairs([string]$name, $rows, [int]$planned, [string]$want, [string]$why = '') {
        $v = Get-PairVerdict $rows $planned
        Test-Case "toggle verdict: $name -> $want" ($v.verdict -eq $want -and $v.why -like "*$why*")
        Write-Output "      $(Format-Verdict 'toggle' $v)"
    }
    # Pairs with a cost, a spread (even steps of a flat spread, SD about 0.58 of the half width) and steps per frame.
    function New-Pairs([int]$count, [double]$cost, [double]$width, [double]$nOn = 6.0, [double]$nOff = 6.0) {
        for ($i = 0; $i -lt $count; $i++) {
            $k = ($i * 7) % $count
            $n = ($nOn + $nOff) / 2
            [pscustomobject]@{ pair = $i; offSpeed = $false; lowN = ($n -lt $MinN); cost = $cost + $width * (2.0 * $k / ($count - 1) - 1); n = $n; nOn = $nOn + 0.002 * ($i % 3); nOff = $nOff; early = 0.1; late = 0.1; guardMs = 20.0 }
        }
    }
    $PairSd = 1.5; $LaunchSd = 0.65; $BaselineMs = 0.13; $MinN = 5.9
    # Planted pairs. Width 2.6 is a spread of about 1.5, the expected one.
    Test-Pairs 'the baseline cost with the expected noise' (New-Pairs 40 0.13 2.6) 40 'PASS'
    Test-Pairs '2 ms per step' (New-Pairs 40 2.0 2.6) 40 'FAIL' 'over the limit'
    Test-Pairs '0.8 ms per step: near the limit' (New-Pairs 40 0.8 2.6) 40 'NO MEASUREMENT' 'bounds'
    Test-Pairs '0.8 ms per step with little noise passes the same limit' (New-Pairs 40 0.8 0.3) 40 'PASS'
    Test-Pairs 'the baseline with three times the noise' (New-Pairs 40 0.13 7.8) 40 'NO MEASUREMENT' 'noise'
    Test-Pairs 'a gain far beyond the noise' (New-Pairs 40 -2.0 2.6) 40 'NO MEASUREMENT' 'gain'
    Test-Pairs 'a sitting lost to a backlog' (@(New-Pairs 20 0.13 2.6) + @(New-Pairs 30 0.13 2.6 5.5 5.5)) 40 'NO MEASUREMENT' '20 valid pairs'
    Test-Pairs 'some pairs lost to a backlog on both sides' (@(New-Pairs 34 0.13 2.6) + @(New-Pairs 12 0.13 2.6 5.5 5.5)) 40 'PASS'
    Test-Pairs 'fewer steps per frame only with the mod on' (@(New-Pairs 34 0.13 1.0) + @(New-Pairs 14 0.5 1.0 5.5 6.0)) 40 'NO MEASUREMENT' 'fewer steps'
    Test-Pairs 'the cost sits in the dropped pairs' (@(New-Pairs 34 0.13 1.0) + @(New-Pairs 14 6.0 1.0 5.5 5.5)) 40 'NO MEASUREMENT' 'dropped ones'
    Test-Case 'toggle verdict: dropped pairs do not raise the limit' ((Get-PairVerdict (New-Pairs 31 0.13 2.6) 40).limit -eq (Get-PairVerdict (New-Pairs 40 0.13 2.6) 40).limit)
    # Two mirrored sittings: a slow moment of the city in the same half of both, on once with the mod on and once with it off
    function New-Couple([double]$cost, [double]$width, [int]$count = 30, [double]$city = 14.0) {
        $two = @()
        foreach ($m in 0, 1) {
            $k = 0
            foreach ($p in @(New-Pairs $count $cost $width)) {
                $first = ($k % 2 -eq 0) -ne ($m -eq 1)
                if ($k -eq 25) { $p.cost += $(if ($first) { $city } else { -$city }) }
                $two += ($p | Add-Member -NotePropertyMembers @{ onFirst = $first; couple = 1 } -PassThru); $k++
            }
        }
        return $two
    }
    $plain = @(New-Couple 0.13 2.6 | ForEach-Object { if ($_.pair -eq 25) { $_.cost = 14.0 }; $_ | Select-Object -Property * -ExcludeProperty couple })
    Test-Pairs 'a slow moment of the city, with the mod on both times' $plain 60 'NO MEASUREMENT' 'bounds'
    Test-Pairs 'mirrored: the same slow moment cancels' (New-Couple 0.13 2.6) 60 'PASS'
    Test-Pairs 'mirrored: 2 ms per step' (New-Couple 2.0 2.6) 60 'FAIL' 'over the limit'
    Test-Pairs 'mirrored: one sitting lost' (@(New-Couple 0.13 2.6) | Select-Object -First 38) 60 'NO MEASUREMENT' '8 mirrored pairs'
    Test-Case 'mirrored: the limit is the one of the plain pairs' ((Get-PairVerdict (New-Couple 0.13 2.6) 60).limit -eq (Get-PairVerdict (New-Pairs 60 0.13 2.6) 60).limit)
    # Halves as the bridge sends them
    function New-Half([int]$i, [bool]$on, [double]$msStep, [double]$n = 6.0, [double]$guardExtra = 0) {
        [pscustomobject]@{ half = $i; on = $on; offSpeed = $false; guardMs = 256 * $msStep + $guardExtra; guardSteps = 256; earlyMs = 384 * $msStep; earlySteps = 384; lateMs = 384 * $msStep; lateSteps = 384
            frames = 768 / $n; cutFrames = 0; minLead = 30; maxRequests = 900; maxMs = 500 }
    }
    $rows = Get-AbPairs @((New-Half 0 $true 31.0 6.0 90), (New-Half 1 $false 30.0), (New-Half 2 $false 30.5), (New-Half 3 $true 31.0), (New-Half 4 $true 31.0))
    Test-Case 'pairs: on minus off whichever comes first, a lone half waits' ($rows.Count -eq 2 -and $rows[0].cost -eq 1.0 -and $rows[1].cost -eq 0.5 -and $rows[0].onFirst -and -not $rows[1].onFirst)
    Test-Case 'pairs: the catch-up after a switch is in the guard, not in the cost' ($rows[0].guardMs -eq 346 -and $rows[0].early -eq 1.0 -and $rows[0].late -eq 1.0)
    $a = (Get-AbPairs @((New-Half 0 $true 33 5.7), (New-Half 1 $false 31 6.0)))[0]; $b = (Get-AbPairs @((New-Half 0 $true 31 6.0), (New-Half 1 $false 33 5.7)))[0]
    Test-Case 'pairs: few steps per frame drop the pair, the same on either side' ($a.lowN -and $b.lowN -and $a.n -eq $b.n -and $a.minLead -eq 30)
    Test-Case 'behind: five pairs, none valid' (Test-Behind (New-Pairs 5 0.13 2.6 5.5 5.6))
    Test-Case 'behind: not before the fifth pair' (-not (Test-Behind (New-Pairs 4 0.13 2.6 5.5 5.6)))
    Test-Case 'behind: a good start whose later pairs drop goes on' (-not (Test-Behind (@(New-Pairs 5 0.13 2.6) + @(New-Pairs 20 0.13 2.6 5.5 5.5))))
    Test-Case 'behind: a high cost does not count, only the steps per frame' (-not (Test-Behind (New-Pairs 5 9.0 2.6)))
    $paused = New-Half 1 $false 30.0; $paused.offSpeed = $true
    Test-Case 'pairs: a pause drops the pair' ((Get-AbPairs @((New-Half 0 $true 31.0), $paused))[0].offSpeed)
    # Recorded launch runs of the 2.0 ms gate (in minus out per pair): none can carry a verdict alone, pooled they do
    Test-Launch 'recorded run A, one pair' @(2.17) 'NO MEASUREMENT'
    Test-Launch 'recorded run B' @(1.70, 2.33) 'NO MEASUREMENT'
    Test-Launch 'recorded run C' @(3.33, 1.93) 'NO MEASUREMENT'
    Test-Launch 'recorded runs A to C pooled' @(2.17, 1.70, 2.33, 3.33, 1.93) 'FAIL'
    Test-Case 'verdict: exit codes' ((Get-VerdictExit 'PASS') -eq 0 -and (Get-VerdictExit 'FAIL') -eq 1 -and (Get-VerdictExit 'NO MEASUREMENT') -eq 3)
    $launchJson = '{"sittings":[{"sitting":"in1","msPerStep":36,"windows":[{"n":6}]},{"sitting":"in2","msPerStep":37,"windows":[{"n":6}]},{"sitting":"in3","msPerStep":37,"windows":[{"n":5.99}]},{"sitting":"out1","msPerStep":34,"windows":[{"n":5.95}]},{"sitting":"out2","msPerStep":34.5,"windows":[{"n":5.98}]},{"sitting":"out3","msPerStep":34.5,"windows":[{"n":6},{"n":5.6}]}]}' | ConvertFrom-Json
    $lp = Get-LaunchPairs $launchJson
    Test-Case 'launch: one window with a backlog drops its pair, the others count' (($lp.diffs -join ' ') -eq '2 2.5' -and $lp.low.Count -eq 1 -and $lp.planned -eq 3)
    Test-Case 'launch: a dropped pair does not raise the limit' ((Get-LaunchVerdict @(0.1, 0.1) 3).limit -eq (Get-LaunchVerdict @(0.1, 0.1, 0.1) 3).limit)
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
$script:loadNames = @($copy.names)
Write-Log "save: '$Save' is only read; the run loads a byte copy, '$($copy.name)' ($(if ($copy.reused) { 'made by an earlier run' } else { 'new copy' }), sha256 $($copy.hash.Substring(0, 16)))"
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
$result = [ordered]@{
    build = "stamp $($dc0.stamp), commit $($dc0.commit)"; note = $Note; save = $Save; loaded = $null; method = $Method; order = ($sittings -join ',')
    baselineMsPerStep = $BaselineMs; pairSd = $PairSd; launchSd = $LaunchSd
    affinity = ('0x{0:X}' -f $Affinity); world = $w.line; playsetBefore = $originalPlayset
}
try {
    $ins = @(); $outs = @(); $pairRows = @(); $behindStarts = @(); $all = $true
    for ($i = 0; $i -lt $sittings.Count -and $all; $i++) {
        $modIn = $sittings[$i] -eq 'in'
        $k = if ($modIn) { $ins.Count + 1 } else { $outs.Count + 1 }
        $tag = "$($sittings[$i])$k"
        $win = $null
        for ($try = 0; $try -le $Restarts; $try++) {
            if ($try) { $tag = "$($sittings[$i])$k-start$($try + 1)"; Write-Log "$tag : the sitting begins again with a new start of the game" }
            $script:behind = $null
            $win = Measure-Sitting $tag $modIn $i
            Stop-Game $tag
            if (-not $script:behind -or $script:foreignGame -or $script:refusal) { break }
            $behindStarts += [pscustomobject]@{ sitting = $tag; pairs = $script:behind }
        }
        if ($script:foreignGame -or -not $win) { $all = $false; break }
        if ($Method -eq 'toggle') {
            $pairRows += @($win | ForEach-Object { $_ | Add-Member -NotePropertyName sitting -NotePropertyValue $tag -PassThru })
            if ($mirrored) { foreach ($row in $win) { $row | Add-Member -NotePropertyName couple -NotePropertyValue ([int][math]::Floor($i / 2) + 1) } }
            Write-Log "$tag : $(@($win | Where-Object { -not $_.offSpeed -and -not $_.lowN }).Count) valid pairs of $(@($win).Count); $(Get-PairNotes $win)"
            $ins += $tag
            continue
        }
        $entry = [pscustomobject]@{ sitting = $tag; msPerStep = [math]::Round(($win | Measure-Object -Property msPerStep -Average).Average, 3); windows = $win }
        if ($modIn) { $ins += $entry } else { $outs += $entry }
    }
    if ($behindStarts.Count) { $result.behindStarts = $behindStarts; Write-Log "starts of the game left out, path workers behind: $(@($behindStarts | ForEach-Object { $_.sitting }) -join ', ')" }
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
        if ($Method -eq 'toggle') {
            $planned = $Pairs * $sittings.Count
            $result.pairsPlanned = $planned; $result.halfSteps = $HalfSteps; $result.guardSteps = $GuardSteps; $result.minN = $MinN; $result.pairs = $pairRows
            $v = Get-PairVerdict $pairRows $planned
            $result.notes = Get-PairNotes $pairRows
            Write-Log "all sittings: $($result.notes); steps per frame on minus off $($v.nOnMinusOff); cost with the dropped pairs $($v.allPairsCost)"
        } else {
            $result.sittings = @($ins) + @($outs)
            $p = Get-LaunchPairs ([pscustomobject]$result)
            $v = Get-LaunchVerdict $p.diffs $p.planned
            $result.differencesMsPerStep = @($p.diffs | ForEach-Object { [math]::Round($_, 3) }); $result.droppedPairs = $p.low
            Write-Log "differences: $(($p.diffs | ForEach-Object { '{0:+0.00;-0.00}' -f $_ }) -join ' ') ms per step$(if ($p.low.Count) { "; dropped, under $MinN steps per frame: $($p.low -join ', ')" })"
        }
        $result.costMsPerStep = $v.cost; $result.limitMsPerStep = $v.limit; $result.judged = $v
        $result.verdict = $v.verdict
        $exit = Get-VerdictExit $v.verdict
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
