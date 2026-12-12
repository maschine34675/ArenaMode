# Named SptRoot so that the verification runner forwards an explicit -SptRoot (it does so only to a parameter of that
# name); -SptPath, the old name, still works.
param([Alias('SptPath')][string]$SptRoot = ([IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../..'))))
$SptPath = $SptRoot
. (Join-Path $PSScriptRoot '../Read-ArenaInstalledSnapshot.ps1')
. (Join-Path $PSScriptRoot '../Invoke-ArenaSourceChecks.ps1')
$arenaSnapshotRoot = $SptPath
$arenaLayoutSnapshot = Read-ArenaInstalledSnapshot $arenaSnapshotRoot
try {
$ErrorActionPreference = 'Stop'
$pickupRepo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$pickupSource = Join-Path $pickupRepo 'ArenaMode.Client/Pickups'
$pickupEvidence = Join-Path $pickupRepo ('artifacts/pickup-checks/' + [guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($pickupEvidence)
$pickupInputs = @{}
$pickupBound = @('ArenaMode.Client/Plugin.cs','ArenaMode.Client/ArenaController.cs','ArenaMode.Client/Hud/ArenaHud.cs',
    'ArenaMode.Client/Hud/ArenaPowerupPanel.cs','ArenaMode.Client/Kits/KitModels.cs',
    'ArenaMode.Shared/ArenaAreaCatalog.cs','ArenaMode.Shared/ArenaMapCatalog.cs','ArenaMode.Shared/ArenaBotSpawnPolicy.cs',
    'ArenaMode.Shared/ArenaTeamBoxCatalog.cs','ArenaMode.Shared/ArenaEquatorTeamSpawns.cs')
$pickupBound += @(Get-ChildItem -LiteralPath $pickupSource -File | ForEach-Object { 'ArenaMode.Client/Pickups/' + $_.Name })
$pickupBound += @(Get-ChildItem -LiteralPath $PSScriptRoot -File | ForEach-Object { 'tools/ArenaPickupChecks/' + $_.Name })
foreach ($path in $pickupBound) { $pickupInputs[$path] = (Get-ArenaObservedFileHash -LiteralPath (Join-Path $pickupRepo $path)).Hash }
# The installed-data case reads every ported map, Iceberg included. Iceberg ships only in an
# ArenaMapPort build that carries arena_iceberg (the published 0.4.0 has none): fail loudly.
$pickupIceberg = Join-Path $SptPath 'SPT_Runtime/user/mods/ArenaMapPort/db/arena_iceberg/base.json'
if (!(Test-Path -LiteralPath $pickupIceberg)) {
    throw "Installed Iceberg data missing: $pickupIceberg. ArenaPickupChecks requires an ArenaMapPort build that ships arena_iceberg (the feature build 0.4.0+32fda33 or a later release)."
}
# Chop Shop likewise ships only in an unreleased ArenaMapPort build (feature/autoservice 0.5.0+b7876d3;
# the published 0.5.0 has the same version string and no Chop Shop): fail loudly, never skip.
$pickupAutoService = Join-Path $SptPath 'SPT_Runtime/user/mods/ArenaMapPort/db/arena_autoservice/base.json'
if (!(Test-Path -LiteralPath $pickupAutoService)) {
    throw "Installed Chop Shop data missing: $pickupAutoService. ArenaPickupChecks requires an ArenaMapPort build that ships arena_autoservice (the unreleased feature/autoservice build 0.5.0+b7876d3 or a later release)."
}
# Block (arena_yard) likewise ships only in an ArenaMapPort build that carries it (the installed
# 0.6.0+1d8faa8 has the same version string as the published 0.6.0, which has no Block): fail loudly, never skip.
$pickupYard = Join-Path $SptPath 'SPT_Runtime/user/mods/ArenaMapPort/db/arena_yard/base.json'
if (!(Test-Path -LiteralPath $pickupYard)) {
    throw "Installed Block data missing: $pickupYard. ArenaPickupChecks requires an ArenaMapPort build that ships arena_yard."
}
# Fort (arena_prison) and Skybridge (arena_railwaystation) ship only in the unreleased ArenaMapPort feature/v1.0.0
# build: fail loudly, never skip.
$pickupPrison = Join-Path $SptPath 'SPT_Runtime/user/mods/ArenaMapPort/db/arena_prison/base.json'
if (!(Test-Path -LiteralPath $pickupPrison)) {
    throw "Installed Fort data missing: $pickupPrison. ArenaPickupChecks requires an ArenaMapPort build that ships arena_prison."
}
$pickupRailway = Join-Path $SptPath 'SPT_Runtime/user/mods/ArenaMapPort/db/arena_railwaystation/base.json'
if (!(Test-Path -LiteralPath $pickupRailway)) {
    throw "Installed Skybridge data missing: $pickupRailway. ArenaPickupChecks requires an ArenaMapPort build that ships arena_railwaystation."
}
$pickupInstalled = @{}
foreach ($path in @('BepInEx/plugins/maschine-ArenaMode/maschine-ArenaMode.Client.dll','BepInEx/plugins/maschine-Redeploy.Core.dll',
    'SPT_Runtime/user/mods/ArenaMode/maschine-ArenaMode.Server.dll','EscapeFromTarkov_Data/Managed/Assembly-CSharp.dll',
    'SPT_Runtime/SPT_Data/database/locations/factory4_day/base.json','SPT_Runtime/SPT_Data/database/locations/factory4_night/base.json',
    'SPT_Runtime/SPT_Data/database/locations/laboratory/base.json','SPT_Runtime/SPT_Data/database/locations/labyrinth/base.json',
    'SPT_Runtime/SPT_Data/database/locations/bigmap/base.json','SPT_Runtime/user/mods/ArenaMapPort/db/arena_equator/base.json',
    'SPT_Runtime/user/mods/ArenaMapPort/db/arena_bay5/base.json','SPT_Runtime/user/mods/ArenaMapPort/db/arena_airpit/base.json',
    'SPT_Runtime/user/mods/ArenaMapPort/db/arena_bowl/base.json','SPT_Runtime/user/mods/ArenaMapPort/db/arena_iceberg/base.json','SPT_Runtime/user/mods/ArenaMapPort/db/arena_autoservice/base.json',
    'SPT_Runtime/user/mods/ArenaMapPort/db/arena_yard/base.json','SPT_Runtime/user/mods/ArenaMapPort/db/arena_prison/base.json',
    'SPT_Runtime/user/mods/ArenaMapPort/db/arena_railwaystation/base.json')) {
    $pickupInstalled[$path] = (Get-ArenaObservedFileHash -LiteralPath (Join-Path $SptPath $path)).Hash
}
# The pickup sources the project compiles from $(PickupSourceRoot); a fault copies all of them into its own
# folder with the one file mutated.
$pickupFiles = @('ArenaPickupRuntime.cs','ArenaPickupState.cs','ArenaPickupLayout.cs','ArenaPickupMapLayout.cs','ArenaPickupGeometry.cs','ArenaPickupWeapons.cs','ArenaHealthPickup.cs','ArenaPowerupState.cs')
try {
    # These are wiring/ownership source contracts only, not simulated visual acceptance.
    $contracts = @(
        @('ArenaMode.Client/Plugin.cs','Pickups.ArenaPickupSettings.Init(Config);'),
        @('ArenaMode.Client/Plugin.cs','Pickups.ArenaPowerups.Enable();'),
        @('ArenaMode.Client/Plugin.cs','Pickups.ArenaInfiniteAmmo.Enable();'),
        @('ArenaMode.Client/Plugin.cs','AddComponent<Pickups.ArenaPickupCapture>()'),
        @('ArenaMode.Client/Plugin.cs','Pickups.ArenaPickupRuntime.Reset();'),
        @('ArenaMode.Client/ArenaController.cs','Pickups.ArenaPickupRuntime.Tick();'),
        @('ArenaMode.Client/Hud/ArenaHud.cs','_powerups.Tick();'),
        @('ArenaMode.Client/Hud/ArenaHud.cs','new ArenaPowerupPanel()'),
        @('ArenaMode.Client/Hud/ArenaPowerupPanel.cs','ArenaPickupRuntime.IsLiveActor(player)'),
        @('ArenaMode.Client/Hud/ArenaPowerupPanel.cs','background.raycastTarget = false'),
        @('ArenaMode.Client/Hud/ArenaPowerupPanel.cs','state.ShieldPoints'),
        @('ArenaMode.Client/Hud/ArenaPowerupPanel.cs','state.DamageSeconds'),
        @('ArenaMode.Client/Hud/ArenaPowerupPanel.cs','state.JumpSeconds'),
        @('ArenaMode.Client/Hud/ArenaPowerupPanel.cs','state.AmmoSeconds'),
        @('ArenaMode.Client/Pickups/ArenaPickupSettings.cs','ArenaPickupWeapons.M60Id'),
        @('ArenaMode.Client/Pickups/ArenaPickupView.cs','"JUMP BOOTS"'),
        @('ArenaMode.Client/Pickups/ArenaPickupCapture.cs','Settings.AreaCaptureAllowInNormalPmc?.Value != true'),
        @('ArenaMode.Client/Pickups/ArenaPickupCapture.cs','ArenaSession.IsExactActiveRaid(game, world)'),
        @('ArenaMode.Client/Pickups/ArenaPickupCapture.cs','settings.playerSide == ESideType.Pmc'),
        @('ArenaMode.Client/Pickups/ArenaPickupCapture.cs','!ArenaSession.ArmedForNextRaid'),
        @('ArenaMode.Client/Pickups/ArenaPickupCapture.cs','ArenaPickupLayouts.Export(directory, file)'),
        @('ArenaMode.Client/Pickups/ArenaPickupView.cs','collider.enabled = false; UnityEngine.Object.Destroy(collider);'),
        @('ArenaMode.Client/Pickups/ArenaPickupView.cs','UnityEngine.Object.Destroy(_material);'),
        @('ArenaMode.Client/Pickups/ArenaPickupView.cs','UnityEngine.Object.Destroy(_beamMaterial);'),
        @('ArenaMode.Client/Pickups/ArenaPickupView.cs','if (_beam != null) _beam.SetActive(available);'),
        @('ArenaMode.Client/Pickups/ArenaPickupView.cs','float beamLength = ArenaPickupGeometry.BeamLength(floor);'),
        @('ArenaMode.Client/Pickups/ArenaPickupSettings.cs','"Development - Pickups", "Enabled", false'),
        @('ArenaMode.Client/Pickups/ArenaPickupLayout.cs','FileMode.CreateNew')
    )
    foreach ($contract in $contracts) {
        $text = [IO.File]::ReadAllText((Join-Path $pickupRepo $contract[0]))
        # Capture explicitly excludes armed ordinary raids using an OR early return.
        $needle = if ($contract[1] -eq '!ArenaSession.ArmedForNextRaid') { '|| ArenaSession.ArmedForNextRaid) return false;' } else { $contract[1] }
        if (!$text.Contains($needle)) { throw "Missing source contract: $($contract[0]) :: $needle" }
    }
    $capture = [IO.File]::ReadAllText((Join-Path $pickupSource 'ArenaPickupCapture.cs'))
    if ($capture -match 'ArenaPowerups\.(Grant|Enable)|ArenaWeaponPickup\.Prepare|ArenaPickupRuntime\.Tick') { throw 'Capture must not activate gameplay.' }
    $view = [IO.File]::ReadAllText((Join-Path $pickupSource 'ArenaPickupView.cs'))
    if ($view -match 'Destroy\(weapon\)|weapon\.transform\.SetParent') { throw 'View must not destroy/reparent native pooled weapon.' }
    $contractCount = $contracts.Count + 2
    Write-Output "ARENA_PICKUP_SOURCE_CONTRACTS_PASSED: $contractCount assertions (not Unity visual proof)"
    $faults = @(
        @{Name='factory-local-anchor';File='ArenaPickupRuntime.cs';Find='|| ArenaPickupGeometry.TryFactoryAnchor(_layout, out anchor);';Replace='|| true;';Failure='isolated local Factory spawn still places all six connected pickups: factory4_day'},
        @{Name='factory-local-rotation';File='ArenaPickupRuntime.cs';Find='if (!TryPlacementAnchor(anchor, out anchor))';Replace='if (false)';Failure='Factory rotation uses the same independent network while player remains isolated: factory4_day'},
        @{Name='factory-minority-anchor';File='ArenaPickupGeometry.cs';Find='members * 2 <= nodes.Count';Replace='false';Failure='Factory quorum cannot bypass native navigation or physical safety: split'},
        @{Name='factory-one-way-anchor';File='ArenaPickupGeometry.cs';Find='!NavMesh.CalculatePath(nodes[j], nodes[i], NavMesh.AllAreas, path)';Replace='false';Failure='Factory quorum cannot bypass native navigation or physical safety: one-way'},
        @{Name='pool-cap-removed';File='ArenaPickupGeometry.cs';Find='seeds.Count < 3 || seeds.Count > MaximumPoolSeeds';Replace='seeds.Count < 3';Failure='pool anchor election stays bounded to sixteen seeds'},
        @{Name='pool-unsorted';File='ArenaPickupGeometry.cs';Find='foreach (var seed in seeds.OrderBy(p => p.x).ThenBy(p => p.z).ThenBy(p => p.y))';Replace='foreach (var seed in seeds)';Failure='pool anchor election is independent of seed order'},
        @{Name='factory-only-runtime';File='ArenaPickupRuntime.cs';Find='else file = ArenaPickupMapLayout.Create(_game, map, area, ArenaPickupSettings.WeaponKit.Value);';Replace='else file = ArenaPickupLayouts.Factory(ArenaPickupSettings.WeaponKit.Value);';Failure='new-map runtime places six pickups through normal live geometry gates'},
        @{Name='sealed-gate-pickups';File='ArenaPickupMapLayout.cs';Find='|| ArenaBotSpawnPolicy.IsExcludedZone(map, row.BotZoneName)';Replace='';Failure='sealed Labs gates, snipers, player entries and malformed seeds cannot become pickups'},
        @{Name='box-pickups';File='ArenaPickupMapLayout.cs';Find='|| formation != null && (formation.Owns(row.Id) || NearBooth(formation, p.x, p.y, p.z))';Replace='';Failure='team-box identity and generic in-box positions excluded: arena_equator'},
        @{Name='short-beam';File='ArenaPickupGeometry.cs';Find='const float maximum = 6f;';Replace='const float maximum = 4f;';Failure='open sky beacon height increased by fifty percent to six metres'},
        @{Name='no-live-rotation';File='ArenaPickupRuntime.cs';Find='private const float AvailableRotationSeconds = 60f;';Replace='private const float AvailableRotationSeconds = 600f;';Failure='unclaimed pickup rotates after sixty gameplay seconds'},
        @{Name='same-cooldown-position';File='ArenaPickupRuntime.cs';Find='                    TryRotate(entry, rearming: true);';Replace='';Failure='collected pickup chooses different safe spot after cooldown'},
        @{Name='rotation-token-alias';File='ArenaPickupState.cs';Find='        ++_reservation;';Replace='';Failure='relocation invalidates the previous appearance'},
        @{Name='rotation-overlaps';File='ArenaPickupRuntime.cs';Find='|| Entries.Any(other => !ReferenceEquals(other, entry) && (other.Floor - floor).sqrMagnitude < 9f)';Replace='';Failure='rotation retains position when only alternative overlaps a fixed pickup'},
        @{Name='rotation-unknown-source';File='ArenaPickupRuntime.cs';Find='&& (entry.Definition.Kind != ArenaPickupKind.Weapon || rearming || entry.Weapon?.IsAvailable == true)';Replace='';Failure='unsafe exchange retains both original appearances: unknownWeapon'},
        @{Name='rotation-unsafe-fallback';File='ArenaPickupRuntime.cs';Find='new Vector3(point.X, point.Y, point.Z), anchor, _builtInLayout,';Replace='new Vector3(point.X, point.Y, point.Z), anchor, true,';Failure='unsafe or unavailable rotation retains old available position: clearance'},
        @{Name='rotation-no-exchange';File='ArenaPickupRuntime.cs';Find='if (TryExchange(entry, candidates, anchor, diagnostics, rearming)) return true;';Replace='';Failure='two occupied available slots exchange without a spare position'},
        @{Name='rotation-native-pending';File='ArenaPickupRuntime.cs';Find='        && entry.Weapon?.IsPending != true';Replace='';Failure='unsafe exchange retains both original appearances: nativePending'},
        @{Name='rotation-exchange-preparing';File='ArenaPickupRuntime.cs';Find='        && entry.State.Phase == ArenaPickupPhase.Available && !entry.Preparing';Replace='        && entry.State.Phase == ArenaPickupPhase.Available';Failure='unsafe exchange retains both original appearances: preparing'},
        @{Name='rotation-exchange-authored';File='ArenaPickupRuntime.cs';Find='if (point == null || reverse == null) continue;';Replace='if (point == null) continue; reverse ??= new ArenaPickupPoint { Id = partner.Definition.Id, Kind = partner.Definition.Kind, X = entry.Definition.X, Y = entry.Definition.Y, Z = entry.Definition.Z };';Failure='unsafe exchange retains both original appearances: asymmetric'},
        @{Name='rotation-exchange-double-move';File='ArenaPickupRuntime.cs';Find='|| Time.time < partner.AvailableSince + AvailableRotationSeconds';Replace='';Failure='cooldown rearm does not displace a newly available partner'},
        @{Name='rotation-float-boundary';File='ArenaPickupRuntime.cs';Find='|| Time.time < partner.AvailableSince + AvailableRotationSeconds';Replace='|| Time.time - partner.AvailableSince < AvailableRotationSeconds';Failure='partner availability accepts the exact float deadline without another minute delay'},
        @{Name='rotation-camping';File='ArenaPickupRuntime.cs';Find='entry.MustLeave.Clear(); entry.NeedsEntry = true;';Replace='entry.MustLeave.Clear();';Failure='actor standing at new spot must leave before collection'},
        @{Name='rotation-retroactive-contact';File='ArenaPickupRuntime.cs';Find='!entry.NeedsEntry && !sample.Fresh';Replace='!sample.Fresh';Failure='relocation cannot collect a preappearance movement segment'},
        @{Name='rotation-stale-disposal';File='ArenaPickupRuntime.cs';Find='if (tickGeneration != Generation) return;';Replace='';Failure='native disposal callback preserves replacement round and creates no orphan weapon'},
        @{Name='overlapping-pickups';File='ArenaPickupRuntime.cs';Find='Entries.Any(other => (rotating || other.Rotating) && (other.Floor - floor).sqrMagnitude < 9f)';Replace='false';Failure='final pickup floors cannot overlap within three metres'},
        @{Name='single-placement-pass';File='ArenaPickupRuntime.cs';Find='if (Entries.Count == _layout.Points.Count) FinishPlacement("complete");';Replace='FinishPlacement("complete");';Failure='failed placement recovers using fresh moved anchor'},
        @{Name='replace-successful-entry';File='ArenaPickupRuntime.cs';Find='if (Entries.Any(placedEntry => placedEntry.Definition.Id == definition.Id)) continue;';Replace='';Failure='partial retries preserve successful entry state and weapon load'},
        @{Name='retry-flood';File='ArenaPickupRuntime.cs';Find='_nextPlacement = Time.time + 1f;';Replace='_nextPlacement = Time.time;';Failure='full placement retries are throttled to one second'},
        @{Name='late-fixed-overlap';File='ArenaPickupRuntime.cs';Find='(rotating || other.Rotating)';Replace='rotating';Failure='late fixed point cannot overlap an already placed rotating point'},
        @{Name='custom-relocates';File='ArenaPickupGeometry.cs';Find='if (!allowNearby) return false;';Replace='';Failure='custom positions never try nearby alternatives'},
        @{Name='unbounded-final-snap';File='ArenaPickupGeometry.cs';Find='delta.x * delta.x + delta.z * delta.z > RelocationRadius * RelocationRadius + .0001f';Replace='false';Failure='final navigation snap outside two metre radius rejected'},
        @{Name='token-alias';File='ArenaPickupState.cs';Find='reservation != _reservation';Replace='false';Failure='foreign token cannot settle'},
        @{Name='teleport-sweep';File='ArenaPickupState.cs';Find='planar + dy * dy <= 25';Replace='true';Failure='teleport does not sweep pickup'},
        @{Name='timeout-rearms';File='ArenaPickupState.cs';Find='if (Phase == ArenaPickupPhase.Pending && now >= _pendingUntil) Retire();';Replace='if (Phase == ArenaPickupPhase.Pending && now >= _pendingUntil) Phase = ArenaPickupPhase.Available;';Failure='timeout retires instead of duplicating'},
        @{Name='area-fallback';File='ArenaPickupLayout.cs';Find='&& string.Equals(layout.AreaId, area, StringComparison.Ordinal)';Replace='&& (layout.AreaId == null || string.Equals(layout.AreaId, area, StringComparison.Ordinal))';Failure='area never falls back to full map'},
        @{Name='body-alias';File='ArenaPickupRuntime.cs';Find='|| !ReferenceEquals(world.GetEverExistedPlayerByID(player.ProfileId), player)';Replace='';Failure='stale or dead local identity rejected before tick'},
        @{Name='fresh-spawn-collects';File='ArenaPickupRuntime.cs';Find='if ((sample.Fresh || entry.NeedsEntry) && inside)';Replace='if (false && inside)';Failure='fresh spawn inside point never collects'},
        @{Name='outward-retry';File='ArenaPickupRuntime.cs';Find='if (!inside && (current - entry.Floor).sqrMagnitude > 2.25f && entry.MustLeave.Remove(player)) continue;';Replace='if (!inside && (current - entry.Floor).sqrMagnitude > 2.25f) entry.MustLeave.Remove(player);';Failure='leaving after failed take must not retry outward sweep'},
        @{Name='projected-wall-bypass';File='ArenaPickupRuntime.cs';Find='if (!ArenaPickupGeometry.LineClear(current + Vector3.up * .6f, entry.Floor + Vector3.up * .6f)) continue;';Replace='';Failure='projected zero length ray cannot bypass current actor wall'},
        @{Name='duplicate-failure-retires';File='ArenaPickupRuntime.cs';Find='if (!entry.State.Complete(reservation, success, Time.time, entry.Definition.RespawnSeconds)) return;';Replace='entry.State.Complete(reservation, success, Time.time, entry.Definition.RespawnSeconds);';Failure='duplicate false callback cannot retire confirmed success'},
        @{Name='anchor-unbounded';File='ArenaPickupRuntime.cs';Find='_placementDeadline = Time.time + 15f;';Replace='_placementDeadline = Time.time + 300f;';Failure='anchor timeout skips round without repeated warning'},
        @{Name='disable-recreates';File='ArenaPickupRuntime.cs';Find='if (ReferenceEquals(_disabledMatch, match)) return;';Replace='';Failure='disable latch prevents same match recreation'}
    )
    # Baseline, every fault (side by side, each in its own output directory; exactly one site per anchor) and
    # the production sources again, all through the shared helper.
    foreach ($fault in $faults) {
        $fault.Path = Join-Path $pickupSource $fault.File
        $fault.CopyName = $fault.File
        $fault.Prepare = {
            param($Copy, $Directory)
            foreach ($name in $pickupFiles) {
                if ($name -ne (Split-Path -Leaf $Copy)) { Copy-Item -LiteralPath (Join-Path $pickupSource $name) -Destination (Join-Path $Directory $name) }
            }
            "-p:PickupSourceRoot=$Directory"
        }
    }
    Test-ArenaSourceFaults (Join-Path $PSScriptRoot 'ArenaPickupChecks.csproj') 'ARENA_PICKUP_BEHAVIOR_PASSED:' @("-p:PickupSourceRoot=$pickupSource") $faults `
        -FailurePrefix 'ASSERT: ' -RequireSingleSite -Arguments $SptPath
    foreach ($path in $pickupInputs.Keys) {
        if ((Get-ArenaObservedFileHash -LiteralPath (Join-Path $pickupRepo $path)).Hash -ne $pickupInputs[$path]) { throw "Bound source changed; rerun required: $path" }
    }
} finally {
    foreach ($path in $pickupInstalled.Keys) {
        if ((Get-ArenaObservedFileHash -LiteralPath (Join-Path $SptPath $path)).Hash -ne $pickupInstalled[$path]) { throw "Installed binary changed: $path" }
    }
}
[ordered]@{ sourceHashes=$pickupInputs; installedHashes=$pickupInstalled; sourcesUnchanged=$true; installedUnchanged=$true;
    compiledFaultCount=$faults.Count; sourceContractCount=$contractCount; completedUtc=[DateTime]::UtcNow.ToString('o'); evidenceDirectory=$pickupEvidence;
    limitation='Actual production runtime/state/layout/geometry use controlled world, physics/navigation, UI, powerup and native inventory result boundaries. Source contracts inspect wiring only. Native game behavior and visuals require GPU acceptance; no client build or deployment.'
} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $pickupEvidence 'manifest.json')
Write-Output "ARENA PICKUP CHECKS PASSED; $($faults.Count) compiled faults rejected; evidence: $pickupEvidence"

} finally {
    Assert-ArenaInstalledSnapshotUnchanged $arenaLayoutSnapshot $arenaSnapshotRoot
}
