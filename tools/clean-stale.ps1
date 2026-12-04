<#
.SYNOPSIS
  Sends old parked dev copies (SkiResortMod-dev.stale-<yyyyMMdd-HHmmss>, left by world.ps1 -ReplaceAside) to the Recycle Bin,
  one folder at a time, and keeps the newest -Keep.

.DESCRIPTION
  Only folders with exactly that name pattern are touched. A folder is skipped when it is over -MaxGb or holds a junction / link.
  The recycle is the shell's own (SHFileOperation with undo and the "this would delete permanently" warning on), and each folder is
  then looked up in the Recycle Bin: the first one that is not found there stops the run (exit 1). A bulk or silent recycle once
  deleted 33 GB for good. Every removal is appended to clean-stale.log in the folder.

  Exit 0 = done (also nothing to do), 1 = a recycle failed or could not be verified.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\clean-stale.ps1 -WhatIf
#>
param(
    [string]$Dir = (Join-Path $env:USERPROFILE 'Documents\CS2-mods-aside'),
    [int]$Keep = 5,
    [double]$MaxGb = 2,
    [switch]$WhatIf
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $Dir)) { Write-Output "clean-stale: no folder $Dir"; exit 0 }
$Dir = (Get-Item -LiteralPath $Dir).FullName

# Newest first by the time in the name (the rename time; the folder's own LastWriteTime is the build's).
$stale = @(Get-ChildItem -LiteralPath $Dir -Directory -Force |
    Where-Object { $_.Name -cmatch '^SkiResortMod-dev\.stale-\d{8}-\d{6}$' } | Sort-Object Name -Descending)
$old = @($stale | Select-Object -Skip ([Math]::Max(0, $Keep)))
if (-not $old.Count) { Write-Output "clean-stale: $($stale.Count) stale copies, nothing over the $Keep to keep"; exit 0 }

if (-not ('SkiTools.Recycle' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace SkiTools {
    public static class Recycle {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SHFILEOPSTRUCT {
            public IntPtr hwnd; public uint wFunc; public string pFrom; public string pTo; public ushort fFlags;
            [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted; public IntPtr hNameMappings; public string lpszProgressTitle;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHFileOperation(ref SHFILEOPSTRUCT op);
        // FO_DELETE with ALLOWUNDO | NOCONFIRMATION | SILENT | NOERRORUI | WANTNUKEWARNING (a permanent delete asks instead of happening)
        public static int Folder(string path) {
            var op = new SHFILEOPSTRUCT { wFunc = 3, pFrom = path + "\0\0", fFlags = 0x0040 | 0x0010 | 0x0004 | 0x0400 | 0x4000 };
            int code = SHFileOperation(ref op);
            return code != 0 ? code : (op.fAnyOperationsAborted ? -1 : 0);
        }
    }
}
'@
}

function Test-InBin([string]$name) {
    $bin = (New-Object -ComObject Shell.Application).Namespace(10)
    foreach ($item in $bin.Items()) {
        if ($item.Name -eq $name -and "$($item.ExtendedProperty('System.Recycle.DeletedFrom'))" -eq $Dir) { return $true }
    }
    return $false
}

$log = Join-Path $Dir 'clean-stale.log'
$removed = 0
$skipped = 0
$bytes = 0
foreach ($folder in $old) {
    $entries = @(Get-ChildItem -LiteralPath $folder.FullName -Recurse -Force)
    $size = ($entries | Where-Object { -not $_.PSIsContainer } | Measure-Object Length -Sum).Sum
    $links = @($entries | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint })
    if (($folder.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $links.Count) { Write-Output "clean-stale: skip $($folder.Name): it holds a junction or link"; $skipped++; continue }
    if ($size -gt $MaxGb * 1GB) { Write-Output ("clean-stale: skip {0}: {1:N1} GB is over {2} GB" -f $folder.Name, ($size / 1GB), $MaxGb); $skipped++; continue }
    $what = '{0} ({1} files, {2:N0} MB)' -f $folder.Name, @($entries | Where-Object { -not $_.PSIsContainer }).Count, ($size / 1MB)
    if ($WhatIf) { Write-Output "WOULD recycle $what"; continue }
    $code = [SkiTools.Recycle]::Folder($folder.FullName)
    if ($code -ne 0 -or (Test-Path -LiteralPath $folder.FullName)) { Write-Output "clean-stale: STOP: $what was not recycled (code $code)"; exit 1 }
    if (-not (Test-InBin $folder.Name)) {
        Add-Content -LiteralPath $log -Encoding UTF8 -Value ("{0:yyyy-MM-dd HH:mm:ss} NOT FOUND IN THE RECYCLE BIN: {1}" -f (Get-Date), $what)
        Write-Output "clean-stale: STOP: $what is gone but NOT found in the Recycle Bin"
        exit 1
    }
    Add-Content -LiteralPath $log -Encoding UTF8 -Value ("{0:yyyy-MM-dd HH:mm:ss} recycled {1}" -f (Get-Date), $what)
    Write-Output "clean-stale: recycled $what"
    $removed++
    $bytes += $size
}
Write-Output ("clean-stale: {0} stale copies, kept the newest {1}, recycled {2} ({3:N1} GB), skipped {4}" -f $stale.Count, [Math]::Min($Keep, $stale.Count), $removed, ($bytes / 1GB), $skipped)
exit 0
