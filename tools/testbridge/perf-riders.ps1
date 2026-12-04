<#
.SYNOPSIS
  Perf harness for custody riders (docs/research/1.1/PLAN-1.1.md, gates G-P1 / G-P2): the bridge `perf` op with riders off, riders on
  and riders with gear stand-ins, at 1080p and 4K, at sim speeds 1 and 8.

.DESCRIPTION
  Needs a running game with the test bridge, a loaded city with lifts, autosave off. It never saves. Set the camera first and keep the
  game window in front (tools/testbridge/focus-game.ps1): frame times of an unfocused window can be throttled. Cases per size:
  off, riders (op seat, `chairs` first, the rest on anchors), gear (when -GearPrefab is given). The screen size is put back at the end.
  Writes the rows as JSON (-OutFile) and prints a table. Exit 0 = measured, 2 = a bridge call failed.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\testbridge\perf-riders.ps1 -Riders 3000 -GearPrefab <prop> -OutFile perf.json
#>
param(
    [int]$Riders = 1000,
    [string[]]$Sizes = @('1920x1080', '3840x2160'),
    [int[]]$Speeds = @(1, 8),
    [int]$Seconds = 30,
    [int]$SettleSeconds = 10,
    [string]$GearPrefab = '',
    [string]$OutFile = ''
)

$ErrorActionPreference = 'Stop'
$call = Join-Path $PSScriptRoot 'bridge-call.mjs'

function Invoke-Op($request) {
    $b64 = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes(($request | ConvertTo-Json -Compress -Depth 6)))
    $reply = (& node $call --op $b64 --timeout 300) -join '' | ConvertFrom-Json
    if (-not $reply.ok) { throw "op $($request.op) $($request.action): $($reply.error)" }
    return $reply
}

$rows = @()
$start = $null
try {
    $start = (Invoke-Op @{ op = 'status' }).screen
    foreach ($size in $Sizes) {
        $w, $h = $size -split 'x'
        Invoke-Op @{ op = 'settings'; width = [int]$w; height = [int]$h } | Out-Null
        Start-Sleep -Seconds $SettleSeconds
        $cases = @('off', 'riders')
        if ($GearPrefab) { $cases += 'gear' }
        foreach ($case in $cases) {
            Invoke-Op @{ op = 'sim'; speed = 0 } | Out-Null
            if ($case -eq 'off') { Invoke-Op @{ op = 'seat'; action = 'release' } | Out-Null }
            if ($case -eq 'riders') {
                $seated = (Invoke-Op @{ op = 'seat'; action = 'seat'; n = $Riders }).seated
                if ($seated -lt $Riders) { Invoke-Op @{ op = 'seat'; action = 'seat'; n = $Riders - $seated; on = 'anchors' } | Out-Null }
            }
            if ($case -eq 'gear') { Invoke-Op @{ op = 'seat'; action = 'gear'; prefab = $GearPrefab } | Out-Null }
            foreach ($speed in $Speeds) {
                Invoke-Op @{ op = 'sim'; speed = $speed } | Out-Null
                Start-Sleep -Seconds $SettleSeconds
                Invoke-Op @{ op = 'perf'; action = 'start'; label = "$size $case ${speed}x" } | Out-Null
                Start-Sleep -Seconds $Seconds
                $p = Invoke-Op @{ op = 'perf'; action = 'stop' }
                $read = Invoke-Op @{ op = 'seat'; action = 'read' }
                $screen = (Invoke-Op @{ op = 'status' }).screen -join 'x'
                $rows += [pscustomobject]@{ size = $size; screen = $screen; case = $case; speed = $speed; riders = $read.riders; fps = $p.fps
                    p50Ms = $p.p50Ms; p95Ms = $p.p95Ms; p99Ms = $p.p99Ms; simFps = $p.simFramesPerSecond }
            }
        }
        Invoke-Op @{ op = 'sim'; speed = 0 } | Out-Null
        Invoke-Op @{ op = 'seat'; action = 'release' } | Out-Null
    }
} catch {
    Write-Output "perf-riders: $($_.Exception.Message)"
    exit 2
} finally {
    if ($start) {
        try { Invoke-Op @{ op = 'settings'; width = [int]$start[0]; height = [int]$start[1] } | Out-Null }
        catch { Write-Output "perf-riders: the screen size was NOT restored to $($start -join 'x'): $($_.Exception.Message)" }
    }
}
$rows | Format-Table -AutoSize | Out-String -Width 200 | Write-Output
if ($OutFile) { $rows | ConvertTo-Json | Set-Content -LiteralPath $OutFile -Encoding UTF8 }
exit 0
