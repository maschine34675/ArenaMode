param([string]$SptRoot = 'D:\SPT41')
$ErrorActionPreference = 'Stop'
$arenaRepo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$arenaNoDeploy = Join-Path $arenaRepo 'artifacts/equator-no-server-deploy'
if (Test-Path -LiteralPath $arenaNoDeploy) { throw 'No-deploy sentinel must not exist.' }
. (Join-Path $arenaRepo 'tools/Assert-ArenaTestRun.ps1')
$arenaResults = Join-Path $arenaRepo 'artifacts/equator-map-checks'
[void][IO.Directory]::CreateDirectory($arenaResults)
$arenaTrx = Join-Path $arenaResults 'equator-unit.trx'
if (Test-Path -LiteralPath $arenaTrx) { Remove-Item -LiteralPath $arenaTrx }
$arenaPreviousDatabase = $env:SPT_DATABASE
try {
    $env:SPT_DATABASE = Join-Path $SptRoot 'SPT_Runtime/SPT_Data/database'
    # Only Equator's server classes (until 2026-12-12 the whole suite, which was all of them in 2026-09):
    # the whole suite runs once per pass in the runner's own step, and every extra whole-suite host queues
    # at the machine-wide test gate (the trap "The machine's process list is shared by every worker").
    # Config migration, the server admission with its replay and PFT refusals (the whole partial class
    # ArenaAreaServerTests, about 480 tests in about a second; Equator's own parts are in EquatorMapTests.cs
    # and EquatorPftAdmissionTests.cs), the squad refusal on Arena's optional maps, the team boxes, Bay5's
    # migration next to Equator, the generated wave zones and the per-mode admission. EquatorMapTests.cs
    # holds the class EquatorMapConfigTests: a filter on the file name matches nothing, which the
    # families below and the zero-test refusal of Assert-ArenaTestRun turn into a failure. A family proves
    # one passing test of its class, not the class's size.
    & dotnet test (Join-Path $arenaRepo 'ArenaMode.Tests/ArenaMode.Tests.csproj') -c Release "-p:SPTUserMods=$arenaNoDeploy" --nologo `
        --filter 'FullyQualifiedName~EquatorMapConfigTests|FullyQualifiedName~EquatorTeamSpawnTests|FullyQualifiedName~ArenaAreaServerTests|FullyQualifiedName~ExternalMapPitFireTeamTests|FullyQualifiedName~Bay5MapMigrationTests|FullyQualifiedName~LocationMutatorTests|FullyQualifiedName~MapModeAccessTests' `
        --logger 'trx;LogFileName=equator-unit.trx' --results-directory $arenaResults
    if ($LASTEXITCODE -ne 0) { throw 'Arena server tests failed.' }
    $arenaRun = Assert-ArenaTestRun -TrxPath $arenaTrx -RequireFamilies @('EquatorMapConfigTests', 'EquatorTeamSpawnTests',
        'ArenaAreaServerTests.Equator', 'ExternalMapPitFireTeamTests', 'Bay5MapMigrationTests', 'LocationMutatorTests', 'MapModeAccessTests')
    Write-Output "EQUATOR_UNIT total=$($arenaRun.Total) passed=$($arenaRun.Passed) skipped=$($arenaRun.Skipped)"
    foreach ($arenaHarness in @('NativeMenuChecks', 'NativeAreaHookChecks', 'NativeMapViewChecks', 'ArenaLabyrinthAccessChecks', 'AreaConfigChecks')) {
        & dotnet run --project (Join-Path $arenaRepo "tools/$arenaHarness/$arenaHarness.csproj") -c Release
        if ($LASTEXITCODE -ne 0) { throw "$arenaHarness failed." }
    }
    & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'NegativeControls.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'Equator negative controls failed.' }
    & (Join-Path $arenaRepo 'tools/DoubleJumpChecks/Build-Staged.ps1') -SptRoot $SptRoot
    if ($LASTEXITCODE -ne 0) { throw 'Staged Arena client build failed.' }
    if (Test-Path -LiteralPath $arenaNoDeploy) { throw 'Verification unexpectedly created server deployment directory.' }
}
finally { $env:SPT_DATABASE = $arenaPreviousDatabase }
Write-Output 'ARENA_EQUATOR_CHECKS_PASSED'
