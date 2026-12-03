<#
.SYNOPSIS
  T315 beta channel: zips the publish build for a few testers and, only with -Publish, puts it on GitHub as a PRE-release.
  It never touches Paradox Mods.

.DESCRIPTION
  The zip holds files\ (the deploy folder without .pdb) and BETA-README.txt. Testers copy files\ over the subscribed pack folder
  (.cache\Mods\pdx_mods\167215_<n>), the way tools\pack-overlay.ps1 does here: the prefab ids then stay the published ones, so existing
  saves still resolve (T228). A folder under Mods\ would give other ids.

  Gates: tools\release-check.ps1 on the deploy folder must pass (without -Publish its ci check is skipped). -Publish also needs the
  DLL's build stamp to name HEAD, HEAD on origin, and a free tag. Agents use -Publish only on the owner's go.

.PARAMETER Version    "1.1.0-beta.1". Required.
.PARAMETER DeployDir  the build to pack (default: the deploy folder, else Documents\CS2-mods-aside\SkiResortMod-dev).
.PARAMETER OutDir     where the zip goes (default: Documents\CS2-mods-aside\beta).
.PARAMETER Publish    create the GitHub pre-release v<Version> with the zip.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\beta-pack.ps1 -Version 1.1.0-beta.1
#>
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+-beta\.\d+$')][string]$Version,
    [string]$DeployDir,
    [string]$OutDir,
    [switch]$Publish
)

$ErrorActionPreference = 'Stop'
$Repo = Split-Path -Parent $PSScriptRoot
$Tag = "v$Version"
function Fail([string]$why) { Write-Host "beta-pack: refused: $why"; exit 2 }
# Judge git by its exit code only (PowerShell 5.1 turns native stderr into an error record under 'Stop').
function Invoke-Git { $ErrorActionPreference = 'Continue'; $o = & git -C $Repo @args 2>&1; [pscustomobject]@{ code = $LASTEXITCODE; out = (($o | ForEach-Object { "$_" }) -join "`n").Trim() } }

if (-not $DeployDir) {
    $live = Join-Path $env:USERPROFILE 'AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\SkiResortMod'
    $parked = Join-Path $env:USERPROFILE 'Documents\CS2-mods-aside\SkiResortMod-dev'
    $DeployDir = if (Test-Path -LiteralPath (Join-Path $live 'SkiResortMod.dll')) { $live } else { $parked }
}
$dll = Join-Path $DeployDir 'SkiResortMod.dll'
if (-not (Test-Path -LiteralPath $dll)) { Fail "no SkiResortMod.dll in $DeployDir" }
$DeployDir = (Get-Item -LiteralPath $DeployDir).FullName.TrimEnd('\')
$stamp = (Get-Item -LiteralPath $dll).VersionInfo.ProductVersion
Write-Host "beta-pack: $Tag from build $stamp$(if (-not $Publish) { ' (zip only, nothing is published)' })"

$rc = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $PSScriptRoot 'release-check.ps1'), '-DeployDir', $DeployDir)
if (-not $Publish) { $rc += '-SkipCi' }
& powershell @rc | ForEach-Object { Write-Host "  $_" }
if ($LASTEXITCODE -ne 0) { Fail 'release-check failed (above)' }

if ($Publish) {
    $head = (Invoke-Git rev-parse HEAD).out
    if ($stamp -notmatch '\+([0-9a-f]{7,40})$' -or -not $head.StartsWith($Matches[1])) { Fail "the DLL says '$stamp'; HEAD is $($head.Substring(0, 8))" }
    $null = Invoke-Git fetch -q origin
    if (-not (Invoke-Git branch -r --contains $head).out) { Fail 'HEAD is not on origin: push it first' }
    if ((Invoke-Git rev-parse -q --verify "refs/tags/$Tag").code -eq 0 -or (Invoke-Git ls-remote --tags origin "refs/tags/$Tag").out) { Fail "the tag $Tag exists" }
}

if (-not $OutDir) { $OutDir = Join-Path $env:USERPROFILE 'Documents\CS2-mods-aside\beta' }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$zip = Join-Path (Get-Item -LiteralPath $OutDir).FullName "ModularSkiResort-$Version.zip"
if (Test-Path -LiteralPath $zip) { Fail "$zip exists: pick the next beta number" }

$readme = @"
Modular Ski Resort $Version (beta build $stamp)

BEFORE YOU START
- Back up your saves. A city saved with a beta may not load correctly in the published version.
- Use a copy of your city for testing.

INSTALL (game closed)
1. Subscribe to Modular Ski Resort on Paradox Mods and start the game once, so it downloads.
2. Open %USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\.cache\Mods\pdx_mods
3. Copy the folder 167215_<highest number> somewhere safe. This is your way back.
4. Copy everything inside files\ over that 167215_<number> folder and replace the files.

REMOVE
Close the game, delete the 167215_<number> folder, and put your copy back under the same name.
(A Paradox Mods update of the mod also replaces the beta.)

REPORT PROBLEMS
Send Logs\Modding.log, Logs\SkiResortMod.Mod.log and Player.log from the Cities Skylines II folder above.
"@

$stage = Join-Path $env:TEMP "ski-beta-$Version-$PID"
New-Item -ItemType Directory -Force (Join-Path $stage 'files') | Out-Null
try {
    foreach ($f in Get-ChildItem -LiteralPath $DeployDir -Recurse -File -Force) {
        $rel = $f.FullName.Substring($DeployDir.Length + 1)
        if ($f.Extension -eq '.pdb' -or $rel -like '.cpatch\*') { continue }
        $dst = Join-Path $stage "files\$rel"
        New-Item -ItemType Directory -Force (Split-Path $dst) | Out-Null
        Copy-Item -LiteralPath $f.FullName -Destination $dst
    }
    [IO.File]::WriteAllText((Join-Path $stage 'BETA-README.txt'), ($readme -replace "`r?`n", "`r`n"), (New-Object Text.UTF8Encoding $false))
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::CreateFromDirectory($stage, $zip)
} finally {
    Remove-Item -LiteralPath $stage -Recurse -Force -ErrorAction SilentlyContinue
}
$hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
Write-Host ("beta-pack: wrote {0} ({1:N0} MB, SHA256 {2})" -f $zip, ((Get-Item -LiteralPath $zip).Length / 1MB), $hash)

$notes = "Beta build $stamp for testers. Not on Paradox Mods. Read BETA-README.txt in the zip first and back up your saves. SHA256 $hash"
if (-not $Publish) {
    Write-Host "WOULD run (with -Publish): gh release create $Tag <zip> --prerelease --title `"$Tag`" --notes `"...`""
    exit 0
}
$gh = if (Get-Command gh -ErrorAction SilentlyContinue) { 'gh' } else {
    @(Get-ChildItem (Join-Path $env:LOCALAPPDATA 'Microsoft\WinGet\Packages') -Directory -Filter 'GitHub.cli_*' -ErrorAction SilentlyContinue |
        ForEach-Object { Join-Path $_.FullName 'bin\gh.exe' } | Where-Object { Test-Path $_ })[0]
}
if (-not $gh) { Fail 'gh not found' }
& $gh release create $Tag $zip --prerelease --target $head --title $Tag --notes $notes
if ($LASTEXITCODE -ne 0) { Write-Host "beta-pack: 'gh release create' failed (exit $LASTEXITCODE)"; exit 3 }
Write-Host "beta-pack: pre-release $Tag published."
exit 0
