<#
.SYNOPSIS
  Gate for tools/loadcheck.ps1 part (b), r8-testpass B3: Get-NewerPersistedTypes names the persisted types that are newer than a
  save (its release's CHANGELOG "Layout versions" line lacks them), so 0 entities of them on an old save is info, not a FAIL.
  Runs the function alone (taken from the script's syntax tree) against the repo's CHANGELOG and SaveLayouts.cs. No game.
  A new persisted type in a release adds itself to the expected lists below. Exit 0 PASS, else the number of failures.
#>
param([string]$Script = (Join-Path $PSScriptRoot "loadcheck.ps1"))
$ErrorActionPreference = 'Stop'
$ast = [System.Management.Automation.Language.Parser]::ParseFile($Script, [ref]$null, [ref]$null)
$fn = $ast.FindAll({ param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Get-NewerPersistedTypes' }, $true) | Select-Object -First 1
if (-not $fn) { throw 'function not found' }
$Repo = Split-Path -Parent (Split-Path -Parent $Script)
. ([scriptblock]::Create($fn.Extent.Text))
$fail = 0
function Check($stem, [string[]]$want, $wantRelease) {
    $r = Get-NewerPersistedTypes $stem
    $got = ($r.newer -join ',')
    $ok = ($got -eq ($want -join ',')) -and ("$($r.release)" -eq "$wantRelease")
    if (-not $ok) { $script:fail++ }
    Write-Output ("{0} {1}: release={2} newer=[{3}] note={4}" -f $(if ($ok) { 'PASS' } else { 'FAIL' }), $stem, $r.release, $got, $r.note)
}
Check '1.0.3_pdx4_2026-11-19_ashflat' @('SkiAbility', 'SkiAvalancheCannon', 'SkiBusRoute', 'SkiConverted', 'SkiCoverageRow', 'SkiCustodyVehicle', 'SkiGroomingShed', 'SkiLiftNumber', 'SkiLiftService', 'SkiMapArea', 'SkiMapLift', 'SkiMapSlide', 'SkiNews', 'SkiPassPlan', 'SkiPumpHouse', 'SkiRecord', 'SkiSeasonMonth', 'SkiSeasonOpened', 'SkiSeasonPassArea', 'SkiSetting', 'SkiSnowOrder', 'SkiTrail', 'SkiTrailFeature', 'SkiTrailHazard', 'SkiTrailLoad', 'SkiTrailNumber', 'SkiTrailPoint', 'SkiTrailSlide', 'SkiTrailSnow') '1.0.3'
Check 'loadcheck_1.0.3_pdx4_2026-11-19_ashflat' @('SkiAbility', 'SkiAvalancheCannon', 'SkiBusRoute', 'SkiConverted', 'SkiCoverageRow', 'SkiCustodyVehicle', 'SkiGroomingShed', 'SkiLiftNumber', 'SkiLiftService', 'SkiMapArea', 'SkiMapLift', 'SkiMapSlide', 'SkiNews', 'SkiPassPlan', 'SkiPumpHouse', 'SkiRecord', 'SkiSeasonMonth', 'SkiSeasonOpened', 'SkiSeasonPassArea', 'SkiSetting', 'SkiSnowOrder', 'SkiTrail', 'SkiTrailFeature', 'SkiTrailHazard', 'SkiTrailLoad', 'SkiTrailNumber', 'SkiTrailPoint', 'SkiTrailSlide', 'SkiTrailSnow') '1.0.3'
Check '1.0.0_pdx1_2026-11-12_ashflat' @('SkiAbility', 'SkiAvalancheCannon', 'SkiBusRoute', 'SkiConverted', 'SkiCoverageRow', 'SkiCustodyVehicle', 'SkiGroomingShed', 'SkiLiftNumber', 'SkiLiftService', 'SkiMapArea', 'SkiMapLift', 'SkiMapSlide', 'SkiNews', 'SkiPassPlan', 'SkiPumpHouse', 'SkiRecord', 'SkiRulesStamp', 'SkiSeasonMonth', 'SkiSeasonOpened', 'SkiSeasonPassArea', 'SkiSetting', 'SkiSnowOrder', 'SkiTrackPack', 'SkiTrail', 'SkiTrailFeature', 'SkiTrailHazard', 'SkiTrailLoad', 'SkiTrailNumber', 'SkiTrailPoint', 'SkiTrailSlide', 'SkiTrailSnow') '1.0.0'
Check '1.0.1_pdx2_x' @('SkiAbility', 'SkiAvalancheCannon', 'SkiBusRoute', 'SkiConverted', 'SkiCoverageRow', 'SkiCustodyVehicle', 'SkiGroomingShed', 'SkiLiftNumber', 'SkiLiftService', 'SkiMapArea', 'SkiMapLift', 'SkiMapSlide', 'SkiNews', 'SkiPassPlan', 'SkiPumpHouse', 'SkiRecord', 'SkiRulesStamp', 'SkiSeasonMonth', 'SkiSeasonOpened', 'SkiSeasonPassArea', 'SkiSetting', 'SkiSnowOrder', 'SkiTrail', 'SkiTrailFeature', 'SkiTrailHazard', 'SkiTrailLoad', 'SkiTrailNumber', 'SkiTrailPoint', 'SkiTrailSlide', 'SkiTrailSnow') '1.0.1'
Check '1.0.5_pdx6_2026-12-03_corwen' @('SkiAbility', 'SkiAvalancheCannon', 'SkiBusRoute', 'SkiConverted', 'SkiCoverageRow', 'SkiCustodyVehicle', 'SkiGroomingShed', 'SkiLiftNumber', 'SkiLiftService', 'SkiMapArea', 'SkiMapLift', 'SkiMapSlide', 'SkiNews', 'SkiPumpHouse', 'SkiRecord', 'SkiSeasonMonth', 'SkiSeasonOpened', 'SkiSetting', 'SkiSnowOrder', 'SkiTrail', 'SkiTrailFeature', 'SkiTrailHazard', 'SkiTrailLoad', 'SkiTrailNumber', 'SkiTrailPoint', 'SkiTrailSlide', 'SkiTrailSnow') '1.0.5'
Check '1.1.0_pdx7_x' @('SkiAvalancheCannon', 'SkiBusRoute', 'SkiGroomingShed', 'SkiLiftNumber', 'SkiMapArea', 'SkiMapLift', 'SkiMapSlide', 'SkiNews', 'SkiPumpHouse', 'SkiRecord', 'SkiSeasonMonth', 'SkiSeasonOpened', 'SkiSetting', 'SkiSnowOrder', 'SkiTrailLoad', 'SkiTrailSlide') '1.1.0'
Check '1.0.6_dev_x' @() ''
Check 'loaded-city' @() ''
Check '0.9.0_beta' @() ''
Write-Output "test-loadcheck-newer: $(9 - $fail) of 9 PASS, failures=$fail"
exit $fail
