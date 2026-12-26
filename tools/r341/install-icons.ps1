# install-icons.ps1 - puts the 10 redrawn lift icons of gamedata-mirror into the game's ImportedData. Only the PNG files: the .cid files and
# the prefabs stay, so everything that points at an icon shows the new picture.
#
#   powershell -File tools/r341/install-icons.ps1 [-WhatIf] [-Target <a copy of SkiResortIcons, for a test>]
#
# It refuses while Cities2 runs, in the player world (ImportedData is parked there), when a .cid file differs from the mirror, and when a
# live PNG is neither the old nor the new picture. A second run changes nothing. PowerShell 5.1. Exit: 0 ok, 1 refused or failed.
param([string]$Target, [switch]$WhatIf)
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot)
$from = Join-Path $repo 'gamedata-mirror\ImportedData\SkiResortIcons'
$live = -not $Target
if ($live) { $Target = Join-Path $env:USERPROFILE 'AppData\LocalLow\Colossal Order\Cities Skylines II\ImportedData\SkiResortIcons' }

# name -> MD5 of the picture it replaces
$old = [ordered]@{
    'SkiChairliftLine' = '5656bac5d97206175a2a18e9a0ff0327'
    'SkiChairliftLineCard' = '5656bac5d97206175a2a18e9a0ff0327'
    'SkiDetachableLine' = '0f6444fe3b73c4ff34ed25da39408ccf'
    'SkiDetachableLineCard' = '0f6444fe3b73c4ff34ed25da39408ccf'
    'SkiTBarLine' = '09a5b538659fd732268de72c6e36f73c'
    'SkiTBarLineCard' = '09a5b538659fd732268de72c6e36f73c'
    'SkiTBarBaseStationBuilding' = '415f1a09151c04ffe25d50b3e6cc8bb4'
    'SkiTBarBaseStationBuildingCard' = '83b65b4e13d5e80f3060dc7132dcdbdd'
    'SkiTBarTopStationBuilding' = '469f4f1a5adab41ce95166253654c8eb'
    'SkiTBarTopStationBuildingCard' = '45568b6279bd4cdaad17c4db9599861d'
}
function Stop-Refused([string]$why) { Write-Host "refused: $why"; exit 1 }
function Get-Md5([string]$path) { (Get-FileHash -LiteralPath $path -Algorithm MD5).Hash.ToLowerInvariant() }
function Get-Folder { $h = @{}; Get-ChildItem -LiteralPath $Target -File -Recurse | ForEach-Object { $h[$_.FullName] = Get-Md5 $_.FullName }; $h }

if ($live) {
    if (Get-Process -Name Cities2 -ErrorAction SilentlyContinue) { Stop-Refused 'Cities2 is running. Close the game first.' }
    $w = (& (Join-Path $repo 'tools\world.ps1') -World Status -Json) -join '' | ConvertFrom-Json
    if ($w.world -eq 'PLAYER' -or $w.importedParked) { Stop-Refused "wrong world. $($w.line). Run tools\world.ps1 -World Asset first." }
}
if (-not (Test-Path -LiteralPath $Target)) { Stop-Refused "no folder $Target" }

$todo = @()
foreach ($n in $old.Keys) {
    $src = Join-Path $from "$n.png"; $dst = Join-Path $Target "$n.png"
    foreach ($p in $src, "$src.cid", $dst, "$dst.cid") { if (-not (Test-Path -LiteralPath $p)) { Stop-Refused "missing $p" } }
    if ((Get-Md5 "$src.cid") -ne (Get-Md5 "$dst.cid")) { Stop-Refused "$n.png.cid differs from the mirror" }
    $is = Get-Md5 $dst; $new = Get-Md5 $src
    if ($is -eq $new) { continue }
    if ($is -ne $old[$n]) { Stop-Refused "$n.png is neither the old nor the new picture ($is)" }
    $todo += [pscustomobject]@{ Src = $src; Dst = $dst; Md5 = $new; Name = $n }
}
if ($WhatIf) { $todo | ForEach-Object { "WOULD replace $($_.Name).png" }; "dry run: $($todo.Count) of $($old.Count) to replace"; exit 0 }

$before = Get-Folder
$todo | ForEach-Object { Copy-Item -LiteralPath $_.Src -Destination $_.Dst -Force; "replaced $($_.Name).png" }
$after = Get-Folder
$bad = @($todo | Where-Object { $after[(Get-Item -LiteralPath $_.Dst).FullName] -ne $_.Md5 } | ForEach-Object { "$($_.Name).png is not the new picture" })
$mine = @($todo | ForEach-Object { (Get-Item -LiteralPath $_.Dst).FullName })
$bad += @(@($before.Keys) + @($after.Keys) | Sort-Object -Unique | Where-Object { $mine -notcontains $_ -and $before[$_] -ne $after[$_] } | ForEach-Object { "$_ changed" })
if ($bad) { $bad | ForEach-Object { Write-Host "FAIL $_" }; exit 1 }
"PASS: $($todo.Count) replaced, $($old.Count - $todo.Count) already new, every .cid and every other file unchanged ($($after.Count) files)"
