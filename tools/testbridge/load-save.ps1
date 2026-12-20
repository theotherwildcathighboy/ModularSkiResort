<#
.SYNOPSIS
  Loads a save by name in the running game and proves that this save is the one that loaded.

.DESCRIPTION
  helpers.js __dload (the pause menu by DOM events, dialogs answered until the load starts), then wait-ready.ps1 -Load -Expect
  (READY, and the game's menu.lastSaveName reads the name), then the helpers again (a load can reload the page): helpers.js plus -Extra (build-helpers.js, power-helpers.js, planner-helpers.js).
  Then it turns the game's autosave off (bridge op autosave, AutoSaveSystem.Enabled, this run of the game only, no settings file change).
  A load builds a new world with autosave ON, and the game prunes older autosaves past its autosave count on every autosave it writes.
  -KeepAutoSave leaves it on. It does not touch the sim speed.

  Exit 0 = loaded and verified. 1 = the load did not start or READY timed out, 2 = no game, 3 = loaded something else / not verifiable,
  4 = loaded and verified, but autosave could not be turned off (it is still ON: turn it off before the test runs).

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\testbridge\load-save.ps1 -Name 'bridge-torture'
#>
param(
    [Parameter(Mandatory = $true)][string]$Name,
    [int]$TimeoutSec = 900,
    # Helper files (beside this script) injected after helpers.js, before the load and again after it. T327: a load can reload the page and
    # then every window.__ helper is gone, so `__doze` (build-helpers.js) read undefined in the wave-5 slot. pm-helpers.js is not in the
    # default list: it subscribes to Placemaker's events. Pass -Extra @() for helpers.js alone.
    [string[]]$Extra = @('build-helpers.js', 'power-helpers.js', 'planner-helpers.js'),
    # Leave the game's autosave on after the load (a test that wants the vanilla autosave).
    [switch]$KeepAutoSave
)

$call = Join-Path $PSScriptRoot 'bridge-call.mjs'
$helpers = Join-Path $PSScriptRoot 'helpers.js'
function Install-Helpers {
    & node $call --inject $helpers --force | Out-Null
    if ($LASTEXITCODE -ne 0) { return $false }
    foreach ($f in $Extra) {
        $p = Join-Path $PSScriptRoot $f
        if (-not (Test-Path $p)) { Write-Output "load-save: extra helper '$f' not found, skipped"; continue }
        & node $call --inject $p --force | Out-Null
        if ($LASTEXITCODE -ne 0) { Write-Output "load-save: extra helper '$f' did not inject"; return $false }
    }
    return $true
}
function ConvertTo-B64([string]$text) { [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($text)) }

if (-not (Get-Process Cities2 -ErrorAction SilentlyContinue)) { Write-Output 'load-save: Cities2 is not running'; exit 2 }
if (-not (Install-Helpers)) { Write-Output 'load-save: the helpers could not be injected'; exit 1 }
$since = Get-Date
$js = '__dload(' + (ConvertTo-Json $Name) + ')'
$reply = (& node $call --js (ConvertTo-B64 $js) --timeout $TimeoutSec) -join '' | ConvertFrom-Json
Write-Output "load-save: $($reply.value)$($reply.error)"
if (-not $reply.ok -or "$($reply.value)" -notmatch '^loading ') { Write-Output "load-save: '$Name' did NOT load"; exit 1 }
$wait = Join-Path $PSScriptRoot 'wait-ready.ps1'
& powershell -NoProfile -ExecutionPolicy Bypass -File $wait -Load -Since $since.ToString('yyyy-MM-ddTHH:mm:ss.fff') -TimeoutSec $TimeoutSec -Expect $Name
if ($LASTEXITCODE -ne 0) { Write-Output "load-save: '$Name' did NOT load (wait-ready exit $LASTEXITCODE)"; exit $LASTEXITCODE }
if (-not (Install-Helpers)) { Write-Output 'load-save: the helpers could not be injected after the load'; exit 1 }
if ($KeepAutoSave) { Write-Output 'load-save: autosave left as the load set it (-KeepAutoSave)'; exit 0 }
$op = ConvertTo-B64 (@{ op = 'autosave'; on = $false } | ConvertTo-Json -Compress)
$auto = $null
try { $auto = (& node $call --op $op) -join '' | ConvertFrom-Json } catch { $auto = $null }
if ($null -eq $auto -or -not $auto.ok -or $auto.enabled -ne $false) {
    Write-Output "load-save: !!! autosave could NOT be turned off ($($auto.error)): the game may prune older autosaves"
    exit 4
}
Write-Output 'load-save: autosave off for this run of the game'
exit 0
