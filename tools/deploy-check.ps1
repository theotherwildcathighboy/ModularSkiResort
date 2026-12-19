# deploy-check.ps1 - READ-ONLY gate: is what the game runs what the repo says?
# Deploys nothing, builds nothing, writes nothing. Run it before judging ANY field test. Origin: the 2026-10-19
# evening test ran the 10-18 DLL against 10-19 prefabs (docs/research/field/2026-10-19-evening/analysis.md).
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\deploy-check.ps1
#
# The script prints one PASS / STALE / UNKNOWN / FAIL line per check (the source it read is named in brackets), then a summary.
# Exit 0 = every check PASS. Exit 1 = at least one STALE, UNKNOWN or FAIL.
#
# THE STAMP carries NO commit. mod/SkiResortMod/SkiResortMod.csproj (target SkiUiBuild) makes it as
# yyyyMMdd-HHmmss (UTC) + 6 random GUID hex chars. It does this ONLY when the UI bundle is rebuilt (a C#-only rebuild keeps the old
# stamp). "ui-" prefixed = a UI-only npm build. So the stamp proves "same build as" (log vs deployed DLL vs bundle),
# never "equals HEAD". The COMMIT is a second constant, BuildStamp.Commit (target SkiBuildStamp): the git short hash of HEAD at
# build time, "+" appended when mod/ had uncommitted changes, "nogit" when git failed. Check 8 compares it with HEAD.
# File times (what MSBuild's incremental build uses) and git cleanliness decide freshness against the code too. Stamp readers:
#   deployed DLL   - BuildStamp.Value is a const string, found by scanning the DLL bytes (UTF-16) [dll]
#                    BuildStamp.CommitTag ("ski-commit:<hash>[+]") is found the same way         [dll]
#   deployed bundle- SkiResortMod.mjs beside the DLL                                              [mjs]
#   mod log line 3 - "DLL stamp <stamp>, commit <hash>" (Mod.cs LogUiModulePresence), the DLL the GAME loaded [log]
#
# Checks:
#   0 world       FAIL when tools\world.ps1 -World Status reads MIXED (fix: world.ps1 -World Player -Build dev, or -World Asset); no row else
#   1 deploy     the deployed DLL + bundle exist and carry a stamp
#   2 log-stamp   log line 3 stamp == deployed DLL stamp (else the game ran an older deploy: restart it)
#   3 log-time    the log's first line is newer than the deployed DLL's file time (game started after the deploy)
#   4 bundle      bundle stamp == DLL stamp (a mismatched pair blanks the hub); 4b ui-source: ONE UI module registered, from the folder read
#   5 sources     no mod/ source file is newer than the deployed DLL (else: rebuild + deploy. The owner decides)
#   6 git         no uncommitted changes under mod/ (else the deploy cannot be tied to HEAD)
#   7 prefabs     game ImportedData == gamedata-mirror\ (same ownership + include rules as tools\sync-gamedata.ps1, compared by file hashes).
#                 The mirror is a copy of the game side, so a difference means the mirror is behind (run sync-gamedata.ps1)
#                 or the game lacks a file. Mirror-only files are reported, not fatal.
#   8 commit      the deployed DLL's BuildStamp.Commit is HEAD of this checkout, or HEAD changes nothing under mod/ since it (PASS / STALE). "+" = built from uncommitted
#                 changes, "nogit" = built without git: both are STALE (the build cannot be tied to a commit).
#   9 bridge      r55: the deployed test bridge (<Mods>\SkiTestBridge\SkiTestBridge.dll) is built from the compiled sources under
#                 tools\testbridge at HEAD. Its source stamp (SkiTestBridge.csproj target SkiBridgeStamp: "ski-bridge-src:<commit>[+]", the
#                 last commit that changed a *.cs or the csproj) must name HEAD's, or one with no source change since. A bridge built before
#                 r55 has no stamp: file times and the last commit time decide (a fresh worktree reads STALE then). No bridge: PASS.
#  10 bridge-log  r55: the bridge log's first line is newer than the bridge DLL (the game started after the bridge deploy).
# Never builds. Do not build while Cities2.exe runs. This script only reads.


$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$userData = $env:CSII_USERDATAPATH
if (-not $userData) { $userData = Join-Path $env:USERPROFILE "AppData\LocalLow\Colossal Order\Cities Skylines II" }
$modDir = Join-Path $userData "Mods\SkiResortMod"
$dll = Join-Path $modDir "SkiResortMod.dll"
# WHICH BUILD IS READ (r216). The dev mod folder (Mods\SkiResortMod) when its DLL is there: the ASSET world and any plain dev deploy. In the
# PLAYER world (tools\world.ps1: the published pack 167215 + a candidate laid over it by tools\pack-overlay.ps1) the dev folder is parked, so
# the script reads the overlay instead: <userData>\.cache\Mods\pdx_mods\167215_<highest n>\SkiResortMod.dll + .mjs. The overlay copies keep
# the build's file times; the "log-time" check compares the game start with the later of the DLL file time and the moment the overlay was
# laid (pack-overlay.ps1 -Do Status -Json, "laidAt"). The first output lines name the build read and the world (tools\world.ps1 -World Status).
# A pack with no overlay reads the shipped DLL: its commit tag is the release's, so "commit" reads STALE, which is true.
# The PLAYER world: the dev folder is parked, the game runs the pack folder (+ overlay): read that build instead.
$buildSource = "dev mod folder"
$laidAt = $null
if (-not (Test-Path $dll)) {
    $packDirs = @(Get-ChildItem (Join-Path $userData ".cache\Mods\pdx_mods") -Directory -Filter "167215_*" -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^167215_\d+$' } | Sort-Object { [int]($_.Name -split '_')[1] } -Descending)
    if ($packDirs.Count -gt 0 -and (Test-Path (Join-Path $packDirs[0].FullName "SkiResortMod.dll"))) {
        $modDir = $packDirs[0].FullName
        $dll = Join-Path $modDir "SkiResortMod.dll"
        $buildSource = "pack folder $($packDirs[0].Name)"
        try {
            $ov = (& (Join-Path $PSScriptRoot "pack-overlay.ps1") -Do Status -Json) -join '' | ConvertFrom-Json
            if ($ov.overlay) {
                $buildSource += ", overlay '$($ov.label)'"
                if ($ov.laidAt) { $laidAt = [datetime]::Parse($ov.laidAt) }
            } else {
                $buildSource += ", NO overlay (the shipped build)"
            }
        } catch { $buildSource += ", overlay state unreadable" }
    }
}
$mjs = Join-Path $modDir "SkiResortMod.mjs"
$log = Join-Path $userData "Logs\SkiResortMod.Mod.log"
$game = Join-Path $userData "ImportedData"
$mirror = Join-Path $root "gamedata-mirror\ImportedData"
$stampRe = '(?:ui-)?\d{8}-\d{6}-[0-9a-f]{6}'

$results = New-Object System.Collections.Generic.List[object]
function Add-Result([string]$Name, [string]$Status, [string]$Detail) {
    $results.Add([pscustomobject]@{ Name = $Name; Status = $Status; Detail = $Detail })
    $color = @{ PASS = "Green"; STALE = "Red"; UNKNOWN = "Yellow"; FAIL = "Red" }[$Status]
    Write-Host ("{0,-7} {1,-10} {2}" -f $Status, $Name, $Detail) -ForegroundColor $color
}

# The stamp compiled into the DLL: scan for the UTF-16 string at both byte alignments.
function Get-DllStamp([string]$Path) {
    $bytes = [System.IO.File]::ReadAllBytes($Path)
    $found = @()
    foreach ($skip in 0, 1) {
        $text = [System.Text.Encoding]::Unicode.GetString($bytes, $skip, $bytes.Length - $skip - (($bytes.Length - $skip) % 2))
        foreach ($m in [regex]::Matches($text, $stampRe)) { $found += $m.Value }
    }
    $found | Select-Object -Unique
}

# The commit compiled into the DLL (BuildStamp.CommitTag = "ski-commit:<short hash>[+]" or "ski-commit:nogit").
function Get-DllCommit([string]$Path) {
    $bytes = [System.IO.File]::ReadAllBytes($Path)
    $found = @()
    foreach ($skip in 0, 1) {
        $text = [System.Text.Encoding]::Unicode.GetString($bytes, $skip, $bytes.Length - $skip - (($bytes.Length - $skip) % 2))
        foreach ($m in [regex]::Matches($text, 'ski-commit:([0-9a-f]{7,40}\+?|nogit)')) { $found += $m.Groups[1].Value }
    }
    $found | Select-Object -Unique
}

$gameRunning = [bool](Get-Process -Name "Cities2" -ErrorAction SilentlyContinue)
Write-Host "deploy-check: HEAD $(git -C $root rev-parse --short HEAD), game running: $gameRunning, build read: $buildSource, folder: $modDir"
$worldLine = ""
try { $worldLine = ((& (Join-Path $PSScriptRoot "world.ps1") -World Status) -join ' ').Trim() } catch { $worldLine = "unreadable ($($_.Exception.Message))" }
Write-Host "deploy-check: world: $worldLine"

# 0 world (r239): a MIXED world loads the dev mod beside the pack, or ImportedData beside the pack, so the game may run another build or
# other prefabs than the ones the checks below read. That is a FAIL, not a note. PLAYER / ASSET add no row (the world line above names
# them); an unreadable status adds none either.
if ($worldLine -match '^MIXED:\s*(.*)$') {
    $mixed = $Matches[1]
    if ($mixed -match '^(.*?)\s*;\s*run world\.ps1') { $mixed = $Matches[1] }
    Add-Result "world" "FAIL" "[world.ps1 -World Status] the world is MIXED ($mixed): run tools\world.ps1 -World Player -Build dev (the dev build over the pack) or tools\world.ps1 -World Asset, then re-run"
}

# 1 deploy
$dllStamps = @(); $dllTime = $null; $mjsStamps = @()
if (-not (Test-Path $dll)) {
    Add-Result "deploy" "UNKNOWN" "[dll] not found: $dll (never deployed, or Mods folder cleared)"
} else {
    $dllTime = (Get-Item $dll).LastWriteTime
    $dllStamps = @(Get-DllStamp $dll)
    if ($dllStamps.Count -eq 1) {
        $cm = ""; if (@(Get-DllCommit $dll).Count -eq 1) { $cm = ", commit " + @(Get-DllCommit $dll)[0] }
        Add-Result "deploy" "PASS" ("[dll] SkiResortMod.dll stamp {0}{1}, file time {2:yyyy-MM-dd HH:mm}" -f $dllStamps[0], $cm, $dllTime)
    } elseif ($dllStamps.Count -eq 0) {
        Add-Result "deploy" "UNKNOWN" "[dll] no build stamp string in the DLL (built without the UI: 'no-ui'?), file time $($dllTime.ToString('yyyy-MM-dd HH:mm'))"
    } else {
        Add-Result "deploy" "UNKNOWN" "[dll] several stamp-shaped strings in the DLL: $($dllStamps -join ', ')"
    }
}
if (Test-Path $mjs) { $mjsStamps = @([regex]::Matches([System.IO.File]::ReadAllText($mjs), $stampRe) | ForEach-Object { $_.Value } | Select-Object -Unique) }
$dllStamp = if ($dllStamps.Count -eq 1) { $dllStamps[0] } else { $null }
$dllCommits = @(); if (Test-Path $dll) { $dllCommits = @(Get-DllCommit $dll) }
$dllCommit = if ($dllCommits.Count -eq 1) { $dllCommits[0] } else { $null }
$buildId = if ($dllCommit) { "stamp $dllStamp, commit $dllCommit" } else { "stamp $dllStamp" }

# 2 + 3 log
$logStamp = $null; $logStart = $null
if (-not (Test-Path $log)) {
    Add-Result "log-stamp" "UNKNOWN" "[log] not found: $log (the game has not run since Logs\ was cleared)"
    Add-Result "log-time" "UNKNOWN" "[log] not found"
} else {
    $lines = @(Get-Content $log -TotalCount 12)
    $idx = 0
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match "DLL stamp ($stampRe|no-ui)") { $logStamp = $Matches[1]; $idx = $i + 1; break }
    }
    if ($lines.Count -gt 0 -and $lines[0] -match '^\[(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2})') {
        $logStart = [datetime]::ParseExact($Matches[1], "yyyy-MM-dd HH:mm:ss", $null)
    }
    if (-not $logStamp) {
        Add-Result "log-stamp" "UNKNOWN" "[log] no 'DLL stamp' in the first 12 lines (log layout changed, or the mod did not load)"
    } elseif (-not $dllStamp) {
        Add-Result "log-stamp" "UNKNOWN" "[log] line $idx says $logStamp, [dll] stamp unreadable"
    } elseif ($logStamp -eq $dllStamp) {
        Add-Result "log-stamp" "PASS" "[log line $idx vs dll] both $dllStamp"
    } else {
        Add-Result "log-stamp" "STALE" "[log line $idx vs dll] the game ran $logStamp, the deployed DLL is ${dllStamp}: restart the game before judging"
    }
    # When the build reached the game: the DLL file time, or the later moment an overlay was laid (the copy keeps the build's file time).
    $deployTime = $dllTime
    if ($dllTime -and $laidAt -and $laidAt -gt $dllTime) { $deployTime = $laidAt }
    if (-not $logStart -or -not $deployTime) {
        Add-Result "log-time" "UNKNOWN" "[log line 1 vs dll file time] unreadable"
    } elseif ($logStart -ge $deployTime) {
        Add-Result "log-time" "PASS" ("[log line 1 vs dll file / overlay time] game started {0:yyyy-MM-dd HH:mm}, after the deploy {1:yyyy-MM-dd HH:mm}" -f $logStart, $deployTime)
    } else {
        Add-Result "log-time" "STALE" ("[log line 1 vs dll file / overlay time] game started {0:yyyy-MM-dd HH:mm}, BEFORE the deploy {1:yyyy-MM-dd HH:mm}: the log is from an older DLL" -f $logStart, $deployTime)
    }
}

# 4 bundle
if (-not $dllStamp) {
    Add-Result "bundle" "UNKNOWN" "[dll] stamp unreadable"
} elseif (-not (Test-Path $mjs)) {
    Add-Result "bundle" "UNKNOWN" "[mjs] SkiResortMod.mjs not found beside the DLL"
} elseif ($mjsStamps.Count -eq 1 -and $mjsStamps[0] -eq $dllStamp) {
    Add-Result "bundle" "PASS" "[mjs vs dll] both $dllStamp"
} else {
    Add-Result "bundle" "STALE" "[mjs vs dll] bundle has '$($mjsStamps -join ', ')', DLL has $dllStamp"
}

# 4b ui-source: which copies of the UI module the last session registered (Logs\Modding.log, "Registered UI Module"). Every registered copy
# is a host location of the one coui host "ui-mods" (ModManager.InitializeUIModules, 1.7.0f1): with the dev folder AND the pack enabled,
# the game may serve the pack's bundle to a dev DLL. Fix: one world (tools\world.ps1 -World Status), e.g. PLAYER with -Build dev, or the
# ASSET playset (pack off).
$modding = Join-Path $userData "Logs\Modding.log"
if (-not (Test-Path $modding)) {
    Add-Result "ui-source" "UNKNOWN" "[Modding.log] not found"
} else {
    $uiPaths = @(Select-String -Path $modding -Pattern 'Registered UI Module \{"m_ModuleId":"SkiResortMod".*\[assetdb://([^\]]+)/SkiResortMod\.mjs\]' -ErrorAction SilentlyContinue |
        ForEach-Object { $_.Matches[0].Groups[1].Value } | Sort-Object -Unique)
    $readTail = (($modDir -replace '\\', '/').TrimEnd('/') -split '/' | Select-Object -Last 2) -join '/'   # Mods/SkiResortMod or pdx_mods/167215_<n>
    if ($uiPaths.Count -eq 0) {
        Add-Result "ui-source" "UNKNOWN" "[Modding.log] no 'Registered UI Module' line for SkiResortMod (the mod did not load, or the log was cleared)"
    } elseif ($uiPaths.Count -gt 1) {
        Add-Result "ui-source" "STALE" "[Modding.log] the last session registered $($uiPaths.Count) copies of the UI module ($($uiPaths -join ', ')): the game serves ONE bundle for both, maybe not the build read. Use one world: tools\world.ps1 -World Status"
    } elseif ($uiPaths[0] -like "*$readTail") {
        Add-Result "ui-source" "PASS" "[Modding.log] one UI module, from $($uiPaths[0]) (the folder read)"
    } else {
        Add-Result "ui-source" "STALE" "[Modding.log] the UI module came from $($uiPaths[0]), not from the folder read ($readTail)"
    }
}

# 5 sources newer than the deployed DLL
if (-not $dllTime) {
    Add-Result "sources" "UNKNOWN" "[dll] not deployed"
} else {
    $skip = '\\(obj|bin|node_modules|build)\\'
    $src = @()
    $src += Get-ChildItem (Join-Path $root "mod\SkiResortMod") -Recurse -File -Include *.cs, *.csproj, *.targets, *.props -ErrorAction SilentlyContinue
    $src += Get-ChildItem (Join-Path $root "mod\SkiResortUI\src"), (Join-Path $root "mod\SkiResortUI\tools") -Recurse -File -ErrorAction SilentlyContinue
    $src += Get-ChildItem (Join-Path $root "mod\SkiResortUI") -File -Include package.json, webpack.config.js, tsconfig.json, mod.json -ErrorAction SilentlyContinue
    $src = @($src | Where-Object { $_.FullName -notmatch $skip })
    $newer = @($src | Where-Object { $_.LastWriteTime -gt $dllTime } | Sort-Object LastWriteTime -Descending)
    if ($newer.Count -eq 0) {
        Add-Result "sources" "PASS" ("[{0} files under mod/ vs dll file time] none newer than {1:yyyy-MM-dd HH:mm}" -f $src.Count, $dllTime)
    } else {
        $top = ($newer | Select-Object -First 3 | ForEach-Object { "{0} ({1:MM-dd HH:mm})" -f $_.Name, $_.LastWriteTime }) -join ", "
        Add-Result "sources" "STALE" ("[mod/ file times vs dll file time] {0} of {1} source files are newer than the deployed DLL ({2:yyyy-MM-dd HH:mm}); newest: {3}" -f $newer.Count, $src.Count, $dllTime, $top)
    }
}

# 6 git cleanliness under mod/
try {
    $dirty = @(git -C $root status --porcelain -- mod/ 2>$null)
    $head = (git -C $root rev-parse --short HEAD).Trim()
    if ($dirty.Count -eq 0) { Add-Result "git" "PASS" "[git status mod/] clean at HEAD $head" }
    else { Add-Result "git" "STALE" "[git status mod/] $($dirty.Count) uncommitted path(s) at HEAD $head, e.g. $(($dirty | Select-Object -First 3) -join '; ')" }
} catch {
    Add-Result "git" "UNKNOWN" "[git] $($_.Exception.Message)"
}

# 7 prefabs: game ImportedData vs gamedata-mirror (ownership + include rules of tools\sync-gamedata.ps1)
if (-not (Test-Path $game)) {
    Add-Result "prefabs" "UNKNOWN" "[ImportedData] not found: $game"
} elseif (-not (Test-Path $mirror)) {
    Add-Result "prefabs" "UNKNOWN" "[gamedata-mirror] not found: $mirror"
} else {
    $include = @("*.Prefab", "*.cid", "*.loc", "*.png")
    function Get-Owned([string]$Base) {
        $out = @{}
        Get-ChildItem $Base -Directory | Where-Object { $_.Name -like "Ski*" -or $_.Name -eq "c030ee3ff256df91" } | ForEach-Object {
            Get-ChildItem $_.FullName -Recurse -File -Include $include | ForEach-Object {
                $out[$_.FullName.Substring($Base.Length).TrimStart('\')] = $_.FullName
            }
        }
        $out
    }
    $g = Get-Owned $game; $m = Get-Owned $mirror
    $differ = New-Object System.Collections.Generic.List[string]
    $gameOnly = New-Object System.Collections.Generic.List[string]
    $mirrorOnly = New-Object System.Collections.Generic.List[string]
    foreach ($rel in $g.Keys) {
        if (-not $m.ContainsKey($rel)) { $gameOnly.Add($rel); continue }
        if ((Get-FileHash $g[$rel] -Algorithm SHA256).Hash -ne (Get-FileHash $m[$rel] -Algorithm SHA256).Hash) { $differ.Add($rel) }
    }
    foreach ($rel in $m.Keys) { if (-not $g.ContainsKey($rel)) { $mirrorOnly.Add($rel) } }
    $bad = $differ.Count + $gameOnly.Count
    $note = if ($mirrorOnly.Count) { "; $($mirrorOnly.Count) mirror-only file(s) (the game lacks them; sync never deletes): $((@($mirrorOnly) | Select-Object -First 3) -join ', ')" } else { "" }
    if ($bad -eq 0 -and $mirrorOnly.Count -eq 0) {
        Add-Result "prefabs" "PASS" "[ImportedData vs gamedata-mirror] $($g.Count) files identical"
    } elseif ($bad -eq 0) {
        Add-Result "prefabs" "PASS" "[ImportedData vs gamedata-mirror] $($g.Count) game files identical$note"
    } else {
        $ex = @($differ) + @($gameOnly | ForEach-Object { "$_ (not in mirror)" })
        Add-Result "prefabs" "STALE" "[ImportedData vs gamedata-mirror] $($differ.Count) differ, $($gameOnly.Count) game-only of $($g.Count); e.g. $((@($ex) | Select-Object -First 3) -join ', '); run tools\sync-gamedata.ps1 if the game side is right$note"
    }
}

# 8 commit: the commit compiled into the deployed DLL vs HEAD of this checkout
try {
    $headNow = (git -C $root rev-parse --short HEAD).Trim()
    if (-not $dllTime) {
        Add-Result "commit" "UNKNOWN" "[dll] not deployed"
    } elseif (-not $dllCommit) {
        Add-Result "commit" "UNKNOWN" "[dll] no commit tag in the DLL (built before the commit was stamped in, or the tag is not unique): rebuild + deploy"
    } elseif ($dllCommit -eq "nogit") {
        Add-Result "commit" "STALE" "[dll] built without git (nogit): the deploy cannot be tied to a commit; HEAD is $headNow"
    } elseif ($dllCommit.EndsWith("+")) {
        Add-Result "commit" "STALE" "[dll vs HEAD] built from $($dllCommit.TrimEnd('+')) WITH uncommitted changes under mod/ ($dllCommit), HEAD is ${headNow}: commit, then rebuild + deploy"
    } elseif ($headNow.StartsWith($dllCommit) -or $dllCommit.StartsWith($headNow)) {
        Add-Result "commit" "PASS" "[dll vs HEAD] both $headNow"
    } else {
        # A later commit that changes nothing under mod/ (docs, tools, tests) leaves the deployed DLL current.
        git -C $root cat-file -e "$dllCommit^{commit}" 2>$null
        $known = ($LASTEXITCODE -eq 0)
        $same = $false
        if ($known) {
            git -C $root diff --quiet $dllCommit HEAD -- mod
            $same = ($LASTEXITCODE -eq 0)
        }
        if ($same) {
            Add-Result "commit" "PASS" "[dll vs HEAD] built from ${dllCommit}; HEAD is ${headNow}, with no change under mod/ since"
        } else {
            Add-Result "commit" "STALE" "[dll vs HEAD] the deployed DLL is built from ${dllCommit}, HEAD is ${headNow}: rebuild + deploy (or the deploy came from another worktree)"
        }
    }
} catch {
    Add-Result "commit" "UNKNOWN" "[git] $($_.Exception.Message)"
}

# 9 + 10 bridge: the deployed test bridge (tools\testbridge, dev only, deploys to <Mods>\SkiTestBridge) vs its sources. r49
# ran a bridge built before r48: the r48 ops `labels` and `denyNames` were missing and nobody noticed until the ops failed. The bridge has
# source stamp since r55 (the last commit that changed a compiled source, SkiTestBridge.csproj SkiBridgeStamp). A bridge built before
# r55 has none: then file times and git decide, as check 5 does for the mod (a compiled source newer than the deployed DLL, or a commit
# that touched one after the deploy, is STALE). The page helpers (helpers.js etc.) are injected from the repo at run time
# and are not checked. No bridge deployed: nothing to check (PASS).
$bridgeDll = Join-Path $userData "Mods\SkiTestBridge\SkiTestBridge.dll"
$bridgeLog = Join-Path $userData "Logs\SkiTestBridge.log"
$bridgeSrc = Join-Path $root "tools\testbridge"
if (-not (Test-Path $bridgeDll)) {
    Add-Result "bridge" "PASS" "[bridge dll] not deployed (no bridge test can run here)"
    Add-Result "bridge-log" "PASS" "[bridge dll] not deployed"
} else {
    $bridgeTime = (Get-Item $bridgeDll).LastWriteTime
    $bsrc = @(Get-ChildItem $bridgeSrc -Recurse -File -Include *.cs, *.csproj -ErrorAction SilentlyContinue | Where-Object { $_.FullName -notmatch '\\(obj|bin)\\' })
    $bnewer = @($bsrc | Where-Object { $_.LastWriteTime -gt $bridgeTime } | Sort-Object LastWriteTime -Descending)
    $bcommit = $null; $bexpect = $null
    try {
        $ct = (git -C $root log -1 --format=%ct -- "tools/testbridge/*.cs" "tools/testbridge/SkiTestBridge.csproj" 2>$null)
        if ($ct) { $bcommit = [DateTimeOffset]::FromUnixTimeSeconds([long]$ct.Trim()).LocalDateTime }
        $bexpect = (git -C $root rev-list -1 HEAD -- "tools/testbridge/*.cs" "tools/testbridge/SkiTestBridge.csproj" 2>$null)
        if ($bexpect) { $bexpect = $bexpect.Trim() }
    } catch { $bcommit = $null; $bexpect = $null }
    # The source stamp (SkiTestBridge.csproj target SkiBridgeStamp): "ski-bridge-src:<commit>[+]" in the DLL bytes (UTF-16).
    $btags = @()
    $bbytes = [System.IO.File]::ReadAllBytes($bridgeDll)
    foreach ($skip in 0, 1) {
        $btext = [System.Text.Encoding]::Unicode.GetString($bbytes, $skip, $bbytes.Length - $skip - (($bbytes.Length - $skip) % 2))
        foreach ($m in [regex]::Matches($btext, 'ski-bridge-src:([0-9a-f]{40}\+?|nogit)')) { $btags += $m.Groups[1].Value }
    }
    $btags = @($btags | Select-Object -Unique)
    $btag = if ($btags.Count -eq 1) { $btags[0] } else { $null }
    if ($btag) {
        $bbase = $btag.TrimEnd('+')
        $bsame = $false
        if ($bexpect -and $bbase -ne "nogit") {
            if ($bbase -eq $bexpect) { $bsame = $true }
            else {
                git -C $root cat-file -e "$bbase^{commit}" 2>$null
                if ($LASTEXITCODE -eq 0) {
                    git -C $root diff --quiet $bbase HEAD -- "tools/testbridge/*.cs" "tools/testbridge/SkiTestBridge.csproj"
                    $bsame = ($LASTEXITCODE -eq 0)
                }
            }
        }
        if ($btag -eq "nogit") {
            Add-Result "bridge" "STALE" "[bridge dll source stamp] built without git (nogit): cannot be tied to the sources. Rebuild it with the game closed: dotnet build tools\testbridge -c Release"
        } elseif ($btag.EndsWith("+")) {
            Add-Result "bridge" "STALE" "[bridge dll source stamp vs HEAD] built from $($bbase.Substring(0, 8)) WITH uncommitted bridge source changes: commit, then rebuild it with the game closed (dotnet build tools\testbridge -c Release)"
        } elseif ($bsame) {
            Add-Result "bridge" "PASS" ("[bridge dll source stamp vs HEAD] built from {0}, the bridge sources at HEAD are the same (deployed {1:yyyy-MM-dd HH:mm})" -f $bbase.Substring(0, 8), $bridgeTime)
        } else {
            $bnow = if ($bexpect) { $bexpect.Substring(0, 8) } else { "unknown" }
            Add-Result "bridge" "STALE" ("[bridge dll source stamp vs HEAD] built from {0}, the bridge sources changed since (last change {1}). Rebuild it with the game closed: dotnet build tools\testbridge -c Release" -f $bbase.Substring(0, 8), $bnow)
        }
    } elseif ($bsrc.Count -eq 0) {
        Add-Result "bridge" "UNKNOWN" "[tools\testbridge] no sources found under $bridgeSrc"
    } elseif ($bnewer.Count -gt 0) {
        $btop = ($bnewer | Select-Object -First 3 | ForEach-Object { "{0} ({1:MM-dd HH:mm})" -f $_.Name, $_.LastWriteTime }) -join ", "
        Add-Result "bridge" "STALE" ("[no source stamp: tools\testbridge file times vs bridge dll] {0} of {1} source files are newer than the deployed bridge ({2:yyyy-MM-dd HH:mm}); newest: {3}. Rebuild it with the game closed: dotnet build tools\testbridge -c Release" -f $bnewer.Count, $bsrc.Count, $bridgeTime, $btop)
    } elseif ($bcommit -and $bcommit -gt $bridgeTime) {
        Add-Result "bridge" "STALE" ("[no source stamp: git log tools\testbridge vs bridge dll] a commit of {0:yyyy-MM-dd HH:mm} changed the bridge sources after the deploy ({1:yyyy-MM-dd HH:mm}). Rebuild it with the game closed: dotnet build tools\testbridge -c Release" -f $bcommit, $bridgeTime)
    } else {
        Add-Result "bridge" "PASS" ("[no source stamp: {0} bridge sources vs bridge dll] none newer than {1:yyyy-MM-dd HH:mm}" -f $bsrc.Count, $bridgeTime)
    }
    $bstart = $null
    if (Test-Path $bridgeLog) {
        $bfirst = @(Get-Content $bridgeLog -TotalCount 1)
        if ($bfirst.Count -gt 0 -and $bfirst[0] -match '^\[(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2})') {
            $bstart = [datetime]::ParseExact($Matches[1], "yyyy-MM-dd HH:mm:ss", $null)
        }
    }
    if (-not $bstart) {
        Add-Result "bridge-log" "UNKNOWN" "[bridge log line 1] not found or unreadable: $bridgeLog"
    } elseif ($bstart -ge $bridgeTime) {
        Add-Result "bridge-log" "PASS" ("[bridge log line 1 vs bridge dll] game started {0:yyyy-MM-dd HH:mm}, after the bridge deploy {1:yyyy-MM-dd HH:mm}" -f $bstart, $bridgeTime)
    } else {
        Add-Result "bridge-log" "STALE" ("[bridge log line 1 vs bridge dll] game started {0:yyyy-MM-dd HH:mm}, BEFORE the bridge deploy {1:yyyy-MM-dd HH:mm}: the running game has the older bridge" -f $bstart, $bridgeTime)
    }
}

$stale = @($results | Where-Object Status -eq "STALE").Count
$unknown = @($results | Where-Object Status -eq "UNKNOWN").Count
$fail = @($results | Where-Object Status -eq "FAIL").Count
$pass = @($results | Where-Object Status -eq "PASS").Count
if ($stale -eq 0 -and $unknown -eq 0 -and $fail -eq 0) {
    Write-Host "SUMMARY: ALL $pass CHECKS PASS - the game runs the deployed build ($buildId) and the prefabs match the mirror." -ForegroundColor Green
    exit 0
}
Write-Host "SUMMARY: $pass PASS, $stale STALE, $unknown UNKNOWN, $fail FAIL - do NOT judge a field test until this is resolved." -ForegroundColor Red
exit 1
