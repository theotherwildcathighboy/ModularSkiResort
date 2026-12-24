# Writes "export hash TAB full method name" for every Burst job of the game (jobname.cjs calls it; run by hand only to debug).
# It asks the Burst compiler of the Unity package that the modding toolchain installed, by reflection, for the methods of Game.dll and its
# references, and lets the compiler name them. It compiles nothing and writes only -Out and -Cache. Windows PowerShell 5.1.
param([Parameter(Mandatory)][string]$Out, [Parameter(Mandatory)][string]$Cache, [Parameter(Mandatory)][string]$Managed, [string]$Burst)
$ErrorActionPreference = 'Stop'
trap { $e = $_.Exception; while ($e) { $e.GetType().Name + ': ' + $e.Message; $e = $e.InnerException }; exit 1 }
[System.Diagnostics.Process]::GetCurrentProcess().PriorityClass = 'BelowNormal'
if (-not $Burst) {
    # The names depend on the package only through the hash rule. 1.8.23 is the version the game is built with; any other is a guess.
    $found = @(Get-ChildItem "$env:LOCALAPPDATA\Unity\cache\packages\packages.unity.com" -Directory -Filter 'com.unity.burst@*' | Sort-Object Name)
    if ($found.Count -eq 0) { 'no com.unity.burst package in the Unity package cache (install the modding toolchain)'; exit 1 }
    $pick = $found | Where-Object { $_.Name -eq 'com.unity.burst@1.8.23' } | Select-Object -First 1
    if (-not $pick) { $pick = $found[-1] }
    $Burst = Join-Path $pick.FullName '.Runtime'
}
# The package's assemblies ask for versions that only bcl.exe's own config redirects: answer by file name.
Add-Type -TypeDefinition @'
using System; using System.IO; using System.Reflection;
public static class BurstFolder {
    static string s_Dir;
    public static void Use(string dir) { s_Dir = dir; AppDomain.CurrentDomain.AssemblyResolve += Resolve; }
    static Assembly Resolve(object sender, ResolveEventArgs e) { var p = Path.Combine(s_Dir, new AssemblyName(e.Name).Name + ".dll"); return File.Exists(p) ? Assembly.LoadFrom(p) : null; }
}
'@
[BurstFolder]::Use($Burst)
[void][Reflection.Assembly]::LoadFrom("$Burst\Burst.Backend.dll")
$compiler = [Reflection.Assembly]::LoadFrom("$Burst\Burst.Compiler.IL.dll")
$bcl = [Reflection.Assembly]::LoadFrom("$Burst\bcl.exe")
$options = [Activator]::CreateInstance($bcl.GetType('Burst.Bcl.BclOptions'), $true)
[Environment]::CurrentDirectory = Split-Path $Out -Parent
$options.CacheDirectory = $Cache
$options.AssemblyFolders.Add($Managed)
$options.RootAssemblies.Add((Join-Path $Managed 'Game.dll'))
$options.IncludeRootAssemblyReferences = $true
$appType = $bcl.GetType('Burst.Bcl.BclApp')
$app = [Activator]::CreateInstance($appType, @($options))
$list = $appType.GetMethod('GetMethodsToCompileBeforeDynamicDispatch', [Reflection.BindingFlags]'Instance,NonPublic,Public').Invoke($app, @())
$encode = $compiler.GetType('Burst.Compiler.IL.Helpers.CecilInterop').GetMethods([Reflection.BindingFlags]'Static,Public,NonPublic') |
    Where-Object { $_.Name -eq 'EncodeMethodToString' -and $_.GetParameters()[0].ParameterType.Name -eq 'MethodReference' } | Select-Object -First 1
$text = New-Object Text.StringBuilder
foreach ($l in $list) { foreach ($g in $l.MethodGroups) { foreach ($m in $g.Methods) {
    [void]$text.Append($m.LinkName).Append("`t").Append($encode.Invoke($null, @($m.MethodReference))).Append("`n") } } }
[IO.File]::WriteAllText($Out, $text.ToString())
'methods: ' + ($text.ToString().Split("`n").Count - 1)
