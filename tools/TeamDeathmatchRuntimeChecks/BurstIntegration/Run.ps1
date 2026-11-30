param([switch] $BaselineOnly, [switch] $CompositionOnly)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../../Invoke-ArenaSourceChecks.ps1')
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../..'))
$sourcePath = Join-Path $repo 'ArenaMode.Client/Bots/BurstSpawnService.cs'
$source = [IO.File]::ReadAllText($sourcePath)
$before = (Get-FileHash -LiteralPath $sourcePath -Algorithm SHA256).Hash
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('arena-tdm-burst-integration-' + [Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($scratch)
$project = Join-Path $PSScriptRoot 'BurstIntegration.csproj'

function Slice([string] $text, [string] $start, [string] $end) {
    $first = $text.IndexOf($start, [StringComparison]::Ordinal)
    $last = $text.IndexOf($end, $first + $start.Length, [StringComparison]::Ordinal)
    if ($first -lt 0 -or $last -le $first) { throw 'Production method extraction boundary missing' }
    return $text.Substring($first, $last - $first)
}
function Get-Extracted([string] $text) {
    $pair = Slice $text '    private static async void SpawnPair(' '    private static bool TryCaptureSpawnLease('
    $faction = Slice $text '    internal static int SpawnFactionBot(' '    private static bool HasRequestedFaction('
    $infected = Slice $text '    internal static bool SpawnInfected(' '    internal static int SpawnFactionBot('
    $guard = Slice $text '    private static bool IsRequestStillCurrent(' '    private static Vector3? GetPlayerPosition('
    $extracted = @"
using EFT;
using EFT.Game.Spawning;
using Comfort.Common;
using UnityEngine;
namespace ArenaMode.Bots;
internal static partial class BurstSpawnService
{
$pair
$infected
$faction
$guard
}
"@
    return $extracted
}
$extracted = Get-Extracted $source
$production = Join-Path $scratch 'production.cs'
[IO.File]::WriteAllText($production, $extracted)
if ($BaselineOnly) {
    $positive = Invoke-ArenaCheckProcess $project @("-p:ExtractedBurstSource=$production")
    if ($positive.Code -ne 0 -or !$positive.Output.Contains('ARENA_TDM_BURST_PREPARATION_CHECKS_PASSED')) {
        throw ('Production burst integration failed: ' + $positive.Output)
    }
    Write-Output $positive.Output.Trim()
}
if (!$BaselineOnly) {
    $faults = @(
        @{ Name = 'equator-unrestricted-preflight'; Find = 'bool available = ArenaTeamBoxRuntime.IsRequired'; Replace = 'bool available = false';
           Failure = 'Equator faction preflight uses team box' },
        @{ Name = 'equator-unrestricted-async-placement'; Find = 'bool boxTeamSpawn = explicitFaction && ArenaTeamBoxRuntime.IsRequired;'; Replace = 'bool boxTeamSpawn = false;';
           Failure = 'Equator replans its own box after profile await' },
        @{ Name = 'equator-invalid-arrival-admitted'; Find = 'bool accepted = boxSpawnLease.Accept(bot?.GetPlayer);'; Replace = 'bool accepted = true;';
           Failure = 'team-box arrival must pass live placement and raid checks before admission' },
        @{ Name = 'equator-pending-position-released'; Find = 'if (!handedToNative) boxSpawnLease?.Dispose();'; Replace = 'boxSpawnLease?.Dispose();';
           Failure = 'native pending or uncertain team-box placement retains its reservation' },
        @{ Name = 'missing-transition'; Find = '|| !IsRequestStillCurrent(beginNativeDispatch, role)'; Replace = '|| false';
           Failure = 'one-shot transition runs after actual await and fresh area placement' },
        @{ Name = 'transition-before-preparation';
           Find = 'data = await creating;';
           Replace = 'IsRequestStillCurrent(beginNativeDispatch, role); data = await creating;';
           Failure = 'submission and real placement never run while profile preparation is unresolved' },
        @{ Name = 'probe-begin-missing'; Find = 'if (explicitFaction) TeamPreparationProbe.Begin(requestId, role);'; Replace = '';
           Failure = 'probe brackets Create: announced before it, closed after its synchronous part, ended after the await' },
        @{ Name = 'probe-sync-missing'; Find = 'finally { if (explicitFaction) TeamPreparationProbe.SyncReturned(); }'; Replace = 'finally { }';
           Failure = 'probe brackets Create: announced before it, closed after its synchronous part, ended after the await' },
        @{ Name = 'missing-public-callback-guard';
           Find = '|| observer == null || requestStillCurrent == null || beginNativeDispatch == null';
           Replace = '|| observer == null || requestStillCurrent == null';
           Failure = 'public faction preflight refuses missing submission ownership' },
        @{ Name = 'missing-inner-callback-guard'; Find = '                    || beginNativeDispatch == null'; Replace = '';
           Failure = 'actual async dispatch also fails closed on a missing transition callback' },
        @{ Name = 'swallowed-callback-failure'; Find = 'return predicate();'; Replace = 'try { return predicate(); } catch { return true; }';
           Failure = 'throwing refused full or stale submission cannot cross native dispatch' },
        @{ Name = 'cancel-uncertain-native'; Find = 'if (explicitFaction && !handedToNative)'; Replace = 'if (explicitFaction)';
           Failure = 'successful native dispatch settles only its own request and never StopSpawn cancels it' },
        @{ Name = 'prefix-rejection-ignored'; Find = 'if (scope.WasRejected)'; Replace = 'if (false)';
           Failure = 'proven prefix rejection cancels only undispatched creation data' },
        @{ Name = 'late-infected-admission'; Find = 'if (role.IsInfected() && !IsRequestStillCurrent(requestStillCurrent, role))';
           Replace = 'if (false)';
           Failure = 'terminal infected callback is retired before observer and releases its reservation' },
        @{ Name = 'late-native-admission'; Find = 'if (explicitFaction && (!IsRequestStillCurrent(requestStillCurrent, role)';
           Replace = 'if (explicitFaction && (false';
           Failure = 'expired native callback is individually retired without cancelling dispatched work' },
        @{ Name = 'infected-handoff-not-owned'; Find = 'if (ownedInfected) handedToNative = true;'; Replace = 'if (false) handedToNative = true;';
           Failure = 'owned infected native handoff stays uncertain until callback even if call throws' },
        @{ Name = 'infected-arrival-role-ignored'; Find = '|| bot.Profile?.Info?.Settings?.Role != role'; Replace = '|| false';
           Failure = 'closed or malformed infected arrival is retired before hostility and observer' },
        @{ Name = 'infected-body-identity-ignored'; Find = '|| !ReferenceEquals(bot.GetPlayer.AIData?.BotOwner, bot)'; Replace = '|| false';
           Failure = 'closed or malformed infected arrival is retired before hostility and observer' },
        @{ Name = 'infected-duplicate-ignored'; Find = 'if ((explicitFaction || ownedInfected) && factionArrivalSeen)'; Replace = 'if (explicitFaction && factionArrivalSeen)';
           Failure = 'same owned infected duplicate does not retire the admitted body' }
    )
    $compositionFaults = @(
        @{ Name='slow-native-admission-refused'; Find='difficulty != BotDifficulty.easy && difficulty != BotDifficulty.normal && difficulty != BotDifficulty.hard';
           Replace='difficulty != BotDifficulty.normal && difficulty != BotDifficulty.hard';
           Failure='all generic slow fast and shooting pairs enter native preparation' },
        @{ Name='unsupported-native-brain-admitted'; Find='difficulty != BotDifficulty.easy && difficulty != BotDifficulty.normal && difficulty != BotDifficulty.hard';
           Replace='false'; Failure='native infected admission rejects unsupported difficulty boss and other faction' },
        @{ Name='boss-role-admitted'; Find='role != WildSpawnType.infectedAssault && role != WildSpawnType.infectedPmc';
           Replace='false && role != WildSpawnType.infectedPmc';
           Failure='native infected admission rejects unsupported difficulty boss and other faction' }
    )
    if($CompositionOnly) { $faults=$compositionFaults } else { $faults+=$compositionFaults }
    foreach ($fault in $faults) {
        # Only the exact extracted production methods are compiled here. The
        # later solo-population path has similar guards but is outside this
        # test; never mutate it or count its anchors as a TDM fault target.
        # So the anchor must be unique in the extracted methods; the helper
        # edits the copy of the whole file, where sites outside them are not
        # compiled, and Prepare extracts the methods from that copy.
        if (($extracted.Split(@($fault.Find), [StringSplitOptions]::None).Count - 1) -ne 1) {
            throw ('Fault anchor is not unique: ' + $fault.Name)
        }
        $fault.Path = $sourcePath
        $fault.Prepare = {
            param($Copy, $Directory)
            $methods = Join-Path $Directory 'extracted.cs'
            [IO.File]::WriteAllText($methods, (Get-Extracted ([IO.File]::ReadAllText($Copy))))
            "-p:ExtractedBurstSource=$methods"
        }
    }
    Test-ArenaSourceFaults $project 'ARENA_TDM_BURST_PREPARATION_CHECKS_PASSED' @("-p:ExtractedBurstSource=$production") $faults -FailurePrefix ''
}
if ($before -ne (Get-FileHash -LiteralPath $sourcePath -Algorithm SHA256).Hash) { throw 'Production burst source changed during integration checks' }
Write-Output 'ARENA_TDM_BURST_PREPARATION_REGRESSION_PASSED'
