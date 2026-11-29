param([string]$SptRoot = 'D:\SPT41')
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$output = Join-Path $repo ('artifacts/skybridge-checks/' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($output) | Out-Null
$targets = Join-Path $repo 'tools/AirPitChecks/NoDeploy.targets'
$sentinel = Join-Path $output 'must-not-deploy'
function Run-Check([string]$name, [string[]]$arguments, [string[]]$programArguments = @()) {
    $log = Join-Path $output ($name + '.log')
    $commandArguments = $arguments + @("-p:CustomAfterMicrosoftCommonTargets=$targets", "-p:SPTUserMods=$sentinel")
    if ($programArguments.Count) { $commandArguments += @('--') + $programArguments }
    & dotnet @commandArguments *> $log
    if ($LASTEXITCODE -ne 0) { Get-Content -LiteralPath $log -Tail 45; throw "$name failed: $log" }
    Get-Content -LiteralPath $log | Select-String -Pattern 'PASSED|passed|Bestanden|assertions|ALL_MAP_NATIVE_CANDIDATES' | ForEach-Object Line
    Write-Output "SKYBRIDGE_CHECK_PASSED $name"
}
# Installed map data is evidence, never rewritten or supplemented by this check.
# Skybridge (location id arena_railwaystation; Arena's own name for it, MapPort's locale says "Arena: Skybridge") ships only in an
# ArenaMapPort build that carries it: the unreleased feature/v1.0.0 (the installed 0.7.0+ build carries the version
# string of the published 0.7.0, which has neither Fort nor Skybridge). The map is still being worked on in
# ArenaMapPort, so this check pins counts and the donor row, not a list of ids. A missing location fails here, loudly,
# instead of silently skipping the installed-data part.
$baseJson = Join-Path $SptRoot 'SPT_Runtime/user/mods/ArenaMapPort/db/arena_railwaystation/base.json'
if (!(Test-Path -LiteralPath $baseJson)) {
    throw "Installed Skybridge data is missing: $baseJson. Install an ArenaMapPort build that ships arena_railwaystation."
}
$map = Get-Content -LiteralPath $baseJson -Raw | ConvertFrom-Json
if ($map.Id -cne 'arena_railwaystation' -or !$map.Enabled) { throw 'Installed Skybridge is missing/disabled.' }
$players = @($map.SpawnPointParams | Where-Object { $_.Categories -contains 'Player' })
$bots = @($map.SpawnPointParams | Where-Object { $_.Categories -contains 'Bot' -or $_.Categories -contains 'BotPmc' })
# Four Player rows (two of them with Sides "All") and at least the 18 Bot/BotPmc rows of the installed build. The
# decisions rest on the counts, not on the ids: the Tactical rule and the default of eight are pinned by
# MapModeAdmissionChecks with the production selector (SKYBRIDGE-GRID, OPENING-SQUAD), so a later MapPort row change needs no
# re-listing of ids here.
if ($players.Count -ne 4) { throw "Installed Skybridge has $($players.Count) Player rows, expected 4." }
if (@($bots | Where-Object BotZoneName -NE 'BotZone_Main').Count) { throw 'Installed Skybridge has a Bot/BotPmc row outside BotZone_Main.' }
if ($bots.Count -lt 18) { throw "Installed Skybridge has $($bots.Count) Bot/BotPmc rows, expected at least 18 (ArenaMapPort feature/v1.0.0, 2026-11-29)." }
# The donor row of the team boxes with its exact floats.
$donor = @($map.SpawnPointParams | Where-Object Id -CEQ 'arena_railwaystation-bot-core-04')
if ($donor.Count -ne 1 -or [double]$donor[0].Position.x -ne -0.9 -or [double]$donor[0].Position.y -ne 1.43 -or [double]$donor[0].Position.z -ne 30.44) {
    throw 'Installed Skybridge donor row arena_railwaystation-bot-core-04 is missing or moved.'
}
if (@($players | Where-Object Infiltration -CNE 'ArenaRailwayStation').Count) { throw 'Installed Skybridge player rows changed infiltration.' }
Write-Output "SKYBRIDGE_INSTALLED_SPAWNS player=$($players.Count) bot=$($bots.Count)"
$previousDatabase = $env:SPT_DATABASE
try {
    $env:SPT_DATABASE = Join-Path $SptRoot 'SPT_Runtime/SPT_Data/database'
    Run-Check 'server' @('test', "$repo/ArenaMode.Tests/ArenaMode.Tests.csproj", '-c', 'Release', '--nologo', '--filter',
        'FullyQualifiedName~FortMapTests|FullyQualifiedName~FortTeamSpawnTests|FullyQualifiedName~SkybridgeMapTests|FullyQualifiedName~SkybridgeTeamSpawnTests|FullyQualifiedName~BlockMapTests|FullyQualifiedName~BlockTeamSpawnTests|FullyQualifiedName~ChopShopMapTests|FullyQualifiedName~ChopShopTeamSpawnTests|FullyQualifiedName~BowlTeamSpawnTests|FullyQualifiedName~IcebergTeamSpawnTests|FullyQualifiedName~IcebergMapTests|FullyQualifiedName~BowlMapTests|FullyQualifiedName~AirPitMapTests|FullyQualifiedName~Bay5MapMigrationTests|FullyQualifiedName~MapModeAccessTests|FullyQualifiedName~OptionalTransportView|FullyQualifiedName~ExpandedFullMapRoute|FullyQualifiedName~UnavailableOptionalMap|FullyQualifiedName~DefaultsUseRealZoneAndSmallMapPopulation')
    foreach ($harness in @('NativeMenuChecks','AreaConfigChecks','AreaMapPreviewChecks','ParticipantMenuChecks',
        'PftPortedMapChecks','PortedCoverChecks','ArenaLightingChecks','SpawnShieldScopeChecks','ArenaExtractionChecks')) {
        Run-Check $harness @('run', '--project', "$repo/tools/$harness/$harness.csproj", '-c', 'Release')
    }
    # This production harness also reads the installed Bot/BotPmc positions;
    # virtual geometry checks are not proof of native clearance or reachability.
    Run-Check 'ArenaPickupChecks' @('run', '--project', "$repo/tools/ArenaPickupChecks/ArenaPickupChecks.csproj", '-c', 'Release') @($SptRoot)
    $faultLog = Join-Path $output 'pft-negative-controls.log'
    & pwsh -NoProfile -File "$repo/tools/AirPitChecks/NegativeControls.ps1" *> $faultLog
    if ($LASTEXITCODE -ne 0) { Get-Content -LiteralPath $faultLog -Tail 40; throw 'PFT fault controls failed.' }
    Get-Content -LiteralPath $faultLog | Select-String 'Rejected compiled fault' | ForEach-Object Line
} finally {
    $env:SPT_DATABASE = $previousDatabase
    if (Test-Path -LiteralPath $sentinel) { throw 'Checks unexpectedly deployed files.' }
}
Write-Output "SKYBRIDGE_INTEGRATION_CHECKS_PASSED logs=$output"
