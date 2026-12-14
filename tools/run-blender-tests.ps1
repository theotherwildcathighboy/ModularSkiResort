# The Blender test suite: every assets\blender\tests\test_*.py headless at BelowNormal, -Jobs (2) at once, a summary, and the SKIP budget:
# a test whose SKIP lines rise above tools\blender-skip-baseline.json fails (a lost input or a silently skipped check).
#   -Tests a,b  only these   -Affected  only those a change since the merge base with -Base (origin/main) reaches (tools\blender-tests.js)
#   -WriteBaseline  a full run with no failure writes the SKIP baseline   -BumpPin  a full green run writes this Blender's version to the pin
#   -Trace  record reads for tools\blender-inputs.js   -Out <dir>  logs + summary (%TEMP%\srm-btests-<time>)   -Resume  keep -Out's passed tests
# Exit: 0 all pass within the budget, 1 a test failed or went over the budget, 2 bad arguments. While a game runs: one job at a time.
param(
    [string[]]$Tests,
    [switch]$Affected,
    [string]$Base = '',
    [int]$Jobs = 2,
    [switch]$WriteBaseline,
    [switch]$BumpPin,
    [switch]$Trace,
    [switch]$Resume,
    [string]$Out = ''
)

$ErrorActionPreference = 'Stop'
$Repo = Split-Path -Parent $PSScriptRoot
$Bdir = Join-Path $Repo 'assets\blender'
$TestDir = Join-Path $Bdir 'tests'
$BaselinePath = Join-Path $PSScriptRoot 'blender-skip-baseline.json'
$PinPath = Join-Path $PSScriptRoot 'blender-version.txt'
$Blender = if ($env:SRM_BLENDER) { $env:SRM_BLENDER } else { 'C:\Program Files (x86)\Steam\steamapps\common\Blender\blender.exe' }
$SkipRx = '\bSKIP(PED)?\b'
$Utf8 = New-Object System.Text.UTF8Encoding($false)

if (-not (Test-Path -LiteralPath $Blender)) { Write-Output "run-blender-tests: no Blender at $Blender (set SRM_BLENDER)"; exit 2 }
$all = @(Get-ChildItem -LiteralPath $TestDir -Filter 'test_*.py' | ForEach-Object { $_.BaseName } | Sort-Object)
$full = -not $Tests -and -not $Affected
if (($WriteBaseline -or $BumpPin) -and -not $full) { Write-Output 'run-blender-tests: -WriteBaseline / -BumpPin need the whole suite (no -Tests, no -Affected)'; exit 2 }

$ver = ((& $Blender --version 2>$null) | Select-Object -First 1) -replace '^Blender\s+(\S+).*$', '$1'
$pin = ([IO.File]::ReadAllText($PinPath)).Trim()
if ($ver -ne $pin) { Write-Output "run-blender-tests: Blender $ver != the pin $pin (tools\blender-version.txt): a full green run with -BumpPin moves the pin" }

if ($Affected) {
    $na = @('tools\blender-tests.js', '--affected', '--json')
    if ($Base) { $na += "--base=$Base" }
    Push-Location $Repo
    try { $aff = (& node @na) | ConvertFrom-Json } finally { Pop-Location }
    if ($LASTEXITCODE -ne 0 -or -not $aff) { Write-Output 'run-blender-tests: tools\blender-tests.js --affected failed'; exit 1 }
    $sel = @($aff.tests)
    $head = "run-blender-tests: $(@($aff.changed).Count) changed file(s) under assets\blender since $($aff.base) ($($aff.mergeBase)), $($sel.Count) test(s) reach them"
    if (@($aff.untested).Count) { $head += "; reached by no test: $(@($aff.untested) -join ', ')" }
    Write-Output $head
    if ($sel.Count -eq 0) { Write-Output 'run-blender-tests: nothing to run - PASS'; exit 0 }
} elseif ($Tests) {
    $sel = @($Tests | ForEach-Object { $_ -split ',' } | Where-Object { $_ } | ForEach-Object { ($_ -replace '\.py$', '') })
    foreach ($t in $sel) { if ($all -notcontains $t) { Write-Output "run-blender-tests: no test $t under assets\blender\tests"; exit 2 } }
} else { $sel = $all }

# The SKIP baseline, and the last full run's seconds per test (the slow tests start first).
$budget = @{}; $secs = @{}
if (Test-Path -LiteralPath $BaselinePath) {
    $bj = [IO.File]::ReadAllText($BaselinePath) | ConvertFrom-Json
    foreach ($p in $bj.skips.PSObject.Properties) { $budget[$p.Name] = [int]$p.Value }
    foreach ($p in $bj.secs.PSObject.Properties) { $secs[$p.Name] = [int]$p.Value }
}
$sel = @($sel | Sort-Object { -1 * $(if ($secs.ContainsKey($_)) { $secs[$_] } else { 0 }) }, { $_ })

if (-not $Out) { $Out = Join-Path $env:TEMP ("srm-btests-{0:yyyyMMdd-HHmmss}" -f (Get-Date)) }
New-Item -ItemType Directory -Force $Out | Out-Null
$traceFile = Join-Path $Out 'trace.jsonl'
if ($Trace -and -not $Resume -and (Test-Path -LiteralPath $traceFile)) { Remove-Item -LiteralPath $traceFile }
Write-Output "run-blender-tests: Blender $ver, $($sel.Count) test(s), up to $([Math]::Max(1, $Jobs)) at once (1 while a game runs), BelowNormal, logs in $Out"

function Get-FreeGb { try { [Math]::Round((Get-CimInstance Win32_OperatingSystem).FreePhysicalMemory / 1MB, 1) } catch { 99 } }

$queue = New-Object System.Collections.Generic.Queue[string]
$running = @{}
$res = @{}
# Each finished test leaves <test>.result ("exit secs skips"); -Resume keeps the passed ones of an interrupted run in the same -Out.
foreach ($t in $sel) {
    $rf = Join-Path $Out "$t.result"
    if ($Resume -and (Test-Path -LiteralPath $rf)) {
        $v = ([IO.File]::ReadAllText($rf)).Trim() -split '\s+'
        if ([int]$v[0] -eq 0) {
            $res[$t] = [pscustomobject]@{ test = $t; exit = 0; secs = [int]$v[1]; skips = [int]$v[2]; log = (Join-Path $Out "$t.log") }
            Write-Output ("  KEPT {0,-36} {1,6} s  {2} SKIP" -f $t, $v[1], $v[2]); continue
        }
    }
    $queue.Enqueue($t)
}
while ($queue.Count -or $running.Count) {
    foreach ($t in @($running.Keys)) {
        $r = $running[$t]
        if (-not $r.p.HasExited) { continue }
        $r.p.WaitForExit()
        $txt = @()
        foreach ($f in $r.log, $r.err) { if (Test-Path -LiteralPath $f) { $txt += @(Get-Content -LiteralPath $f) } }
        $sk = @($txt | Where-Object { $_ -cmatch $SkipRx }).Count
        $res[$t] = [pscustomobject]@{ test = $t; exit = $r.p.ExitCode; secs = [int]((Get-Date) - $r.t0).TotalSeconds; skips = $sk; log = $r.log }
        $running.Remove($t)
        [IO.File]::WriteAllText((Join-Path $Out "$t.result"), "$($r.p.ExitCode) $($res[$t].secs) $sk`n", $Utf8)
        Write-Output ("  {0,-4} {1,-36} {2,6} s  {3} SKIP" -f $(if ($r.p.ExitCode -eq 0) { 'PASS' } else { 'FAIL' }), $t, $res[$t].secs, $sk)
    }
    # The machine rule is read before each start: a game that starts mid-run gets one job at a time.
    $max = if (Get-Process -Name Cities2 -ErrorAction SilentlyContinue) { 1 } else { [Math]::Max(1, $Jobs) }
    while ($queue.Count -and $running.Count -lt $max -and (Get-FreeGb) -ge 6) {
        $t = $queue.Dequeue()
        $log = Join-Path $Out "$t.log"
        $script = Join-Path $TestDir "$t.py"
        if ($Trace) {
            $env:SRM_BTRACE_TARGET = $script; $env:SRM_BTRACE_OUT = $traceFile
            $script = Join-Path $PSScriptRoot 'blender-trace.py'
        }
        $p = Start-Process -FilePath $Blender -ArgumentList "--background --factory-startup --python-exit-code 1 --python `"$script`"" `
            -WorkingDirectory $Bdir -RedirectStandardOutput $log -RedirectStandardError "$log.err" -NoNewWindow -PassThru
        $null = $p.Handle   # keeps the exit code readable after exit (PowerShell 5.1)
        try { $p.PriorityClass = 'BelowNormal' } catch { }
        $running[$t] = [pscustomobject]@{ p = $p; t0 = Get-Date; log = $log; err = "$log.err" }
    }
    Start-Sleep -Milliseconds 500
}
Remove-Item Env:\SRM_BTRACE_TARGET, Env:\SRM_BTRACE_OUT -ErrorAction SilentlyContinue

# ---- the budget and the summary -------------------------------------------------------------------------------------------
$fail = 0; $over = 0; $lines = @()
foreach ($t in ($sel | Sort-Object)) {
    $r = $res[$t]
    $b = if ($budget.ContainsKey($t)) { $budget[$t] } else { 0 }
    $note = ''
    if ($r.exit -ne 0) { $fail++; $note = "FAIL exit $($r.exit)" }
    if ($r.skips -gt $b) { $over++; $note = ($note + " SKIP $($r.skips) > budget $b").Trim() }
    elseif ($r.skips -lt $b) { $note = ($note + " SKIP $($r.skips) < budget $b (-WriteBaseline lowers it)").Trim() }
    $lines += ("{0,-36} exit {1,-3} {2,6} s  SKIP {3,2} / {4,2}  {5}" -f $t, $r.exit, $r.secs, $r.skips, $b, $note)
}
$sumSkips = ($res.Values | Measure-Object -Property skips -Sum).Sum
$verdict = if ($fail -or $over) { 'FAIL' } else { 'PASS' }
$tail = "run-blender-tests: $($sel.Count) test(s), $fail failed, $over over the SKIP budget, $sumSkips SKIP line(s), Blender $ver - $verdict"
if ($over) { $lines += 'run-blender-tests: more SKIPs than the budget: a git-ignored input may be missing (node tools\blender-inputs.js, then --fix)' }
$lines += $tail
[IO.File]::WriteAllText((Join-Path $Out 'summary.txt'), (($lines -join "`n") + "`n"), $Utf8)
$json = '{"blender": "' + $ver + '", "tests": [' + (($sel | Sort-Object | ForEach-Object { $r = $res[$_]; '{"test": "' + $_ + '", "exit": ' + $r.exit + ', "secs": ' + $r.secs + ', "skips": ' + $r.skips + '}' }) -join ', ') + ']}'
[IO.File]::WriteAllText((Join-Path $Out 'summary.json'), $json + "`n", $Utf8)
Write-Output ''
$lines | ForEach-Object { Write-Output $_ }
foreach ($t in ($sel | Sort-Object)) {
    if ($res[$t].exit -ne 0) { Write-Output "---- $t FAILED; last lines of $($res[$t].log):"; Get-Content -LiteralPath $res[$t].log -Tail 15; Get-Content -LiteralPath "$($res[$t].log).err" -Tail 10 }
}

# The baseline is written on purpose: it needs every test to pass, not the old budget (the first run has none).
if ($fail -eq 0 -and $WriteBaseline) {
    $sk = ($all | ForEach-Object { '    "' + $_ + '": ' + $res[$_].skips }) -join ",`n"
    $sc = ($all | ForEach-Object { '    "' + $_ + '": ' + $res[$_].secs }) -join ",`n"
    $text = "{`n  `"blender`": `"$ver`",`n  `"skips`": {`n$sk`n  },`n  `"secs`": {`n$sc`n  }`n}`n"
    [IO.File]::WriteAllText($BaselinePath, $text, $Utf8)
    Write-Output "run-blender-tests: wrote tools\blender-skip-baseline.json ($sumSkips SKIP line(s) in $($all.Count) tests)"
} elseif ($WriteBaseline) { Write-Output 'run-blender-tests: a test failed: the baseline stays as it is' }
if ($verdict -eq 'PASS' -and $BumpPin -and $ver -ne $pin) {
    [IO.File]::WriteAllText($PinPath, "$ver`n", $Utf8)
    Write-Output "run-blender-tests: pin $pin -> $ver (tools\blender-version.txt): commit it with this run's summary"
}
if ($verdict -eq 'FAIL') { exit 1 }
exit 0
