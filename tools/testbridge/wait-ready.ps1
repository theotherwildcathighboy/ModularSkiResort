<#
.SYNOPSIS
  Waits until SkiTestBridge reports READY in its log, without one call into the game's UI (ref/start.md "Wait for ready").

.DESCRIPTION
  The bridge samples its readiness parts twice a second and logs each change as a READY or NOT READY line
  (TestBridgeSystem.Ready.cs). This script reads only SkiTestBridge.log. It sends nothing to the game, so it is safe
  while the UI loads or reloads, which is the window the first bridge or game_eval call must avoid. The one exception is -Load.

  Exit codes: 0 ready, 1 timeout (with -Load also: no load started), 2 the game is not running, 3 (-Expect) the save that
  loaded is not the requested one, or it could not be checked.

.PARAMETER Expect
  With -Load: the name of the requested save. After READY the page's menu.lastSaveName (the game sets it when a load of a
  non-autosave finishes) must read it. Needs node.

.PARAMETER Since
  Only log lines at or after this time count. Default: the start time of the running Cities2 process.
  After a save load or a "return to menu", pass the time the load began: (Get-Date) taken before the click.

.PARAMETER TimeoutSec
  Default 600.

.PARAMETER Load
  Wait for a save load that was just clicked (pass -Since). READY counts only after a MODE line, so the READY that follows a save
  does not pass for a load. A load dialog can show late, after the click returned (the missing-content warning after the discard
  dialog): until the log shows that the load started (PRELOAD, MODE or a "state":"Loading" line), the page is asked every 3 s to
  answer it (__danswerLoad, helpers.js, which the caller injected). Needs node.

.PARAMETER LoadStartSec
  With -Load: give up when no load started after this long. Default 300.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\testbridge\wait-ready.ps1
#>
param(
    [datetime]$Since,
    [int]$TimeoutSec = 600,
    [switch]$Load,
    [int]$LoadStartSec = 300,
    [string]$Expect = ''
)

$log = Join-Path $env:USERPROFILE 'AppData\LocalLow\Colossal Order\Cities Skylines II\Logs\SkiTestBridge.log'
$game = Get-Process Cities2 -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $game) { Write-Output 'wait-ready: Cities2 is not running'; exit 2 }
if (-not $PSBoundParameters.ContainsKey('Since')) { $Since = $game.StartTime }

$pattern = '^\[(\d{4}-\d\d-\d\d \d\d:\d\d:\d\d),(\d{3})\] \[INFO\]\s+(READY|NOT READY|MODE|PRELOAD|WAITING) '
$start = Get-Date
$lastAsk = Get-Date
$CallJs = Join-Path $PSScriptRoot 'bridge-call.mjs'
$ask = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes('__danswerLoad()'))
while ($true) {
    if (-not (Get-Process -Id $game.Id -ErrorAction SilentlyContinue)) { Write-Output 'wait-ready: Cities2 exited'; Write-Output ((& node (Join-Path $PSScriptRoot 'game-exit.mjs') --pid $game.Id --wait 20) -join ' '); exit 2 }
    $last = $null
    $mode = $null
    $started = $false
    if (Test-Path $log) {
        # The game holds the log open for writing: read it shared.
        $fs = [System.IO.File]::Open($log, 'Open', 'Read', 'ReadWrite')
        try { $text = (New-Object System.IO.StreamReader($fs)).ReadToEnd() } finally { $fs.Dispose() }
        foreach ($line in $text -split "`r?`n") {
            $m = [regex]::Match($line, $pattern)
            if (-not $m.Success) { continue }
            $t = [datetime]::ParseExact($m.Groups[1].Value, 'yyyy-MM-dd HH:mm:ss', $null).AddMilliseconds([int]$m.Groups[2].Value)
            if ($t -lt $Since) { continue }
            $kind = $m.Groups[3].Value
            if ($kind -eq 'MODE' -or $kind -eq 'PRELOAD' -or $line.Contains('"state":"Loading"')) { $started = $true }
            if ($kind -eq 'MODE') { $mode = $t } elseif ($kind -eq 'READY' -or $kind -eq 'NOT READY') { $last = @{ kind = $kind; time = $t; line = $line } }
        }
    }
    if ($Load -and -not $started) {
        if (((Get-Date) - $start).TotalSeconds -ge $LoadStartSec) {
            Write-Output "wait-ready: no load started in $LoadStartSec s (a dialog this script does not know?)"
            exit 1
        }
        if (((Get-Date) - $lastAsk).TotalSeconds -ge 3) {
            # The page does not answer once the load runs: a failed call here is expected and says nothing.
            $reply = (& node $CallJs --js $ask --timeout 5) -join ''
            if ($reply -match '"value"\s*:\s*"(missing|discard)"') { Write-Output "wait-ready: late $($Matches[1]) dialog answered Yes" }
            $lastAsk = Get-Date
        }
    }
    if ($last -and $last.kind -eq 'READY' -and (-not $mode -or $last.time -ge $mode) -and (-not $Load -or $mode)) {
        $after = if ($mode) { ' ({0:N1} s after the MODE line)' -f ($last.time - $mode).TotalSeconds } else { '' }
        Write-Output ("wait-ready: READY at {0:HH:mm:ss.fff}{1}" -f $last.time, $after)
        Write-Output $last.line
        if ($Expect) {
            & node $CallJs --inject (Join-Path $PSScriptRoot 'helpers.js') | Out-Null
            $js = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes('__dbinding("menu", "lastSaveName")'))
            $reply = (& node $CallJs --js $js --timeout 30) -join '' | ConvertFrom-Json
            if (-not $reply.ok -or "$($reply.value)" -cne $Expect) {
                Write-Output "wait-ready: LOAD NOT VERIFIED: the last loaded save reads '$($reply.value)$($reply.error)', expected '$Expect'"
                exit 3
            }
            Write-Output "wait-ready: loaded save verified: '$Expect'"
        }
        exit 0
    }
    if (((Get-Date) - $start).TotalSeconds -ge $TimeoutSec) {
        Write-Output "wait-ready: timeout after $TimeoutSec s"
        if ($last) { Write-Output $last.line }
        exit 1
    }
    Start-Sleep -Milliseconds 1000
}
