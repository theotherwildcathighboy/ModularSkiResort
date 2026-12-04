<#
.SYNOPSIS
  Loads a save by name in the running game and proves that this save is the one that loaded.

.DESCRIPTION
  helpers.js __dload (the pause menu by DOM events, dialogs answered until the load starts), then wait-ready.ps1 -Load -Expect
  (READY, and the game's menu.lastSaveName reads the name), then the helpers again (a load can reload the page). It does not
  touch autosave or the sim speed: set them after (a load turns autosave back on).

  Exit 0 = loaded and verified. 1 = the load did not start or READY timed out, 2 = no game, 3 = loaded something else / not verifiable.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\testbridge\load-save.ps1 -Name 'bridge-torture'
#>
param(
    [Parameter(Mandatory = $true)][string]$Name,
    [int]$TimeoutSec = 900
)

$call = Join-Path $PSScriptRoot 'bridge-call.mjs'
$helpers = Join-Path $PSScriptRoot 'helpers.js'
function ConvertTo-B64([string]$text) { [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($text)) }

if (-not (Get-Process Cities2 -ErrorAction SilentlyContinue)) { Write-Output 'load-save: Cities2 is not running'; exit 2 }
& node $call --inject $helpers --force | Out-Null
if ($LASTEXITCODE -ne 0) { Write-Output 'load-save: the helpers could not be injected'; exit 1 }
$since = Get-Date
$js = '__dload(' + (ConvertTo-Json $Name) + ')'
$reply = (& node $call --js (ConvertTo-B64 $js) --timeout $TimeoutSec) -join '' | ConvertFrom-Json
Write-Output "load-save: $($reply.value)$($reply.error)"
if (-not $reply.ok -or "$($reply.value)" -notmatch '^loading ') { Write-Output "load-save: '$Name' did NOT load"; exit 1 }
$wait = Join-Path $PSScriptRoot 'wait-ready.ps1'
& powershell -NoProfile -ExecutionPolicy Bypass -File $wait -Load -Since $since.ToString('yyyy-MM-ddTHH:mm:ss.fff') -TimeoutSec $TimeoutSec -Expect $Name
if ($LASTEXITCODE -ne 0) { Write-Output "load-save: '$Name' did NOT load (wait-ready exit $LASTEXITCODE)"; exit $LASTEXITCODE }
& node $call --inject $helpers --force | Out-Null
exit 0
