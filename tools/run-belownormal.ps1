<#
.SYNOPSIS
  Runs one program at BelowNormal priority, waits, and returns the child's real exit code.

.DESCRIPTION
  Background jobs from Git Bash that used `cmd //c start "" /BELOWNORMAL ... powershell` did nothing and said nothing
  (MSYS2 argument rewriting, `start` detaches and loses the exit code). This helper replaces that pattern:

    powershell -NoProfile -ExecutionPolicy Bypass -File tools\run-belownormal.ps1 -FilePath <exe> [-ArgumentList a,b,c] [-Log out.txt]
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\run-belownormal.ps1 -SelfTest
  -ArgFile <file> reads the arguments from a file, one per line (the shell wrapper uses it: no quoting problems).

  From Git Bash use tools/run-belownormal.sh (same arguments, positional).
  The exit code is the child's. A child that could not start gives 125 and a message on stderr. -Log sends the
  child's stdout to a file and its stderr to <file>.err (a Blender run: pass --python-exit-code 1 as well).
  -SelfTest runs a child that writes a marker file, reports its own priority class and exits 7. It fails (exit 1)
  when the child did not run, ran at another priority, or its exit code did not come back.
#>
param(
    [string]$FilePath,
    [string[]]$ArgumentList = @(),
    [string]$ArgFile,
    [string]$Log,
    [switch]$SelfTest
)

$ErrorActionPreference = 'Stop'

function Invoke-BelowNormal([string]$File, [string[]]$ArgList, [string]$LogFile) {
    $q = foreach ($a in $ArgList) { if ($a -match '[\s"]' -or $a -eq '') { '"' + ($a -replace '"', '\"') + '"' } else { $a } }
    $sp = @{ FilePath = $File; PassThru = $true; NoNewWindow = $true }
    if ($q) { $sp.ArgumentList = ($q -join ' ') }
    if ($LogFile) { $sp.RedirectStandardOutput = $LogFile; $sp.RedirectStandardError = "$LogFile.err" }
    try { $p = Start-Process @sp } catch { [Console]::Error.WriteLine("run-belownormal: cannot start '$File': $($_.Exception.Message)"); return 125 }
    $null = $p.Handle   # PS 5.1: without a cached handle ExitCode can come back empty
    try { $p.PriorityClass = 'BelowNormal' } catch { }   # the child may already be gone: harmless
    $p.WaitForExit()
    return $p.ExitCode
}

if ($SelfTest) {
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ("rbn_selftest_" + [guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $tmp | Out-Null
    $marker = Join-Path $tmp 'marker.txt'
    $child = Join-Path $tmp 'child.ps1'
    $body = 'Start-Sleep -Milliseconds 300; "ran:" + (Get-Process -Id $PID).PriorityClass | Set-Content -LiteralPath $args[0]; exit 7'
    Set-Content -LiteralPath $child -Value $body -Encoding ASCII
    $code = Invoke-BelowNormal 'powershell.exe' @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $child, $marker) $null
    $fails = @()
    if (-not (Test-Path -LiteralPath $marker)) { $fails += 'the child did not run (no marker file)' }
    elseif ((Get-Content -LiteralPath $marker -Raw).Trim() -ne 'ran:BelowNormal') { $fails += "wrong priority: $((Get-Content -LiteralPath $marker -Raw).Trim())" }
    if ($code -ne 7) { $fails += "exit code $code, expected 7" }
    $miss = Invoke-BelowNormal (Join-Path $tmp 'no-such-program.exe') @() $null 2>$null
    if ($miss -ne 125) { $fails += "a missing program gave $miss, expected 125" }
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
    if ($fails) { $fails | ForEach-Object { Write-Host "FAIL run-belownormal self-test: $_" }; exit 1 }
    Write-Host 'PASS run-belownormal self-test: child ran at BelowNormal, exit code 7 returned, missing program gives 125'
    exit 0
}

if ($ArgFile) { $ArgumentList = @(Get-Content -LiteralPath $ArgFile -Encoding UTF8) }
if (-not $FilePath) { [Console]::Error.WriteLine('usage: run-belownormal.ps1 -FilePath <exe> [-ArgumentList a,b] [-Log file] | -SelfTest'); exit 2 }
exit (Invoke-BelowNormal $FilePath $ArgumentList $Log)
