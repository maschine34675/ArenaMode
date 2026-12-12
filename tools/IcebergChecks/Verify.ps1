param([string]$SptRoot = 'D:\SPT41')
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$output = Join-Path $repo ('artifacts/iceberg-checks/' + [guid]::NewGuid().ToString('N'))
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
    Write-Output "ICEBERG_CHECK_PASSED $name"
}
# Installed map data is evidence, never rewritten or supplemented by this check.
# Iceberg ships only in an ArenaMapPort build that carries arena_iceberg (the
# unreleased feature/iceberg build 0.4.0+32fda33 at the time of writing); the
# published 0.4.0 has none. A missing location fails here, loudly, instead of
# silently skipping the installed-data part.
$baseJson = Join-Path $SptRoot 'SPT_Runtime/user/mods/ArenaMapPort/db/arena_iceberg/base.json'
if (!(Test-Path -LiteralPath $baseJson)) {
    throw "Installed Iceberg data is missing: $baseJson. Install an ArenaMapPort build that ships arena_iceberg."
}
$map = Get-Content -LiteralPath $baseJson -Raw | ConvertFrom-Json
if ($map.Id -cne 'arena_iceberg' -or !$map.Enabled) { throw 'Installed Iceberg is missing/disabled.' }
$players = @($map.SpawnPointParams | Where-Object { $_.Categories -contains 'Player' })
$bots = @($map.SpawnPointParams | Where-Object { $_.Categories -contains 'Bot' -or $_.Categories -contains 'BotPmc' })
if ($players.Count -lt 1 -or $bots.Count -lt 6 -or @($bots | Where-Object BotZoneName -NE 'BotZone_Main').Count) {
    throw 'Installed Iceberg has insufficient generic spawns or unexpected bot zones.'
}
if (@($players | Where-Object Infiltration -CNE 'ArenaIceberg').Count) { throw 'Installed Iceberg player rows changed infiltration.' }
Write-Output "ICEBERG_INSTALLED_SPAWNS player=$($players.Count) bot=$($bots.Count)"
$previousDatabase = $env:SPT_DATABASE
try {
    $env:SPT_DATABASE = Join-Path $SptRoot 'SPT_Runtime/SPT_Data/database'
    Run-Check 'server' @('test', "$repo/ArenaMode.Tests/ArenaMode.Tests.csproj", '-c', 'Release', '--nologo', '--filter',
        'FullyQualifiedName~IcebergMapTests|FullyQualifiedName~BowlMapTests|FullyQualifiedName~AirPitMapTests|FullyQualifiedName~Bay5MapMigrationTests|FullyQualifiedName~MapModeAccessTests|FullyQualifiedName~OptionalTransportView|FullyQualifiedName~ExpandedFullMapRoute|FullyQualifiedName~UnavailableOptionalMap|FullyQualifiedName~DefaultsUseRealZoneAndSmallMapPopulation')
    # Only this map's own part: the installed data above and the filtered server classes. The console programs
    # this step also ran here until 2026-12-12 (NativeMenuChecks, AreaConfigChecks, AreaMapPreviewChecks,
    # ParticipantMenuChecks, PftPortedMapChecks, PortedCoverChecks, ArenaLightingChecks, SpawnShieldScopeChecks,
    # ArenaExtractionChecks, and ArenaPickupChecks, which also reads the installed Bot/BotPmc positions) are
    # registered steps that run the same programs, most with mutants on top. The PFT compiled faults of the
    # ported maps (AirPitChecks' negative controls, the same fourteen faults for every map) are one registered
    # step of their own; a pass ran them five times. Name these steps next to this one when a map is checked
    # through -Harness (the trap "A registered step does not rerun another registered step").
} finally {
    $env:SPT_DATABASE = $previousDatabase
    if (Test-Path -LiteralPath $sentinel) { throw 'Checks unexpectedly deployed files.' }
}
Write-Output "ICEBERG_INTEGRATION_CHECKS_PASSED logs=$output"
