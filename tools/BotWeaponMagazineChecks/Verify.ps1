[CmdletBinding()]
param([string]$Database)
$ErrorActionPreference = 'Stop'
$repo = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent
# The runner sets SPT_DATABASE for every step; run by hand, the installed game is the default.
if (-not $Database) { $Database = if ($env:SPT_DATABASE) { $env:SPT_DATABASE } else { 'D:\SPT41\SPT_Runtime\SPT_Data\database' } }
$Database = [IO.Path]::GetFullPath($Database)
if (-not (Test-Path -LiteralPath (Join-Path $Database 'templates\items.json'))) { throw "No item database under $Database" }
$env:SPT_DATABASE = $Database
. (Join-Path $repo 'tools/Invoke-ArenaSourceChecks.ps1')
. (Join-Path $repo 'tools/Assert-ArenaTestRun.ps1')

# The harness links ArenaBotWeaponMagazineCheck.cs (the rule, the line, the counter) and
# ArenaBotWeaponMagazinePatch.cs (the gate, what is not a bot, the levels) and runs them over hand-made bots and
# over every weapon of the installed database. Every mutant below is a copy of one of the two files with one
# literal changed and must fail the check it names. There is no mod ProjectReference and no deployment target here.
$check = Join-Path $repo 'ArenaMode.Server/Services/ArenaBotWeaponMagazineCheck.cs'
$patch = Join-Path $repo 'ArenaMode.Server/Patches/ArenaBotWeaponMagazinePatch.cs'
$slots = '["FirstPrimaryWeapon", "SecondPrimaryWeapon", "Holster"]'
$rootCompare = '|| !string.Equals(item.ParentId, rootId, StringComparison.OrdinalIgnoreCase))'
$overflow = 'if (number == ArenaBotWeaponMagazineCheck.ReportLimiter.FullLines + 1)'
$faults = @(
    # ---- the rule: which weapon needs a magazine
    @{ Name='internal-magazine-exempt'; Path=$check; Property='CheckSource';
       Find='&& properties.ReloadMode != ReloadMode.OnlyBarrel';
       Replace='&& properties.ReloadMode is not (ReloadMode.OnlyBarrel or ReloadMode.InternalMagazine)';
       Failure='internal magazine not exempt' },
    @{ Name='barrel-loader-not-exempt'; Path=$check; Property='CheckSource';
       Find='&& properties.ReloadMode != ReloadMode.OnlyBarrel'; Replace=''; Failure='barrel loader needs no magazine' },
    @{ Name='slot-not-asked-for'; Path=$check; Property='CheckSource';
       Find='&& properties.Slots?.Any(slot => slot?.Name == MagazineSlot) == true;'; Replace=';';
       Failure='weapon without a magazine slot not reported' },
    # ---- which items are the bot's weapons
    @{ Name='holster-dropped'; Path=$check; Property='CheckSource';
       Find=$slots; Replace='["FirstPrimaryWeapon", "SecondPrimaryWeapon"]'; Failure='holster checked' },
    @{ Name='second-primary-dropped'; Path=$check; Property='CheckSource';
       Find=$slots; Replace='["FirstPrimaryWeapon", "Holster"]'; Failure='second primary checked' },
    @{ Name='scabbard-scanned'; Path=$check; Property='CheckSource';
       Find=$slots; Replace='["FirstPrimaryWeapon", "SecondPrimaryWeapon", "Holster", "Scabbard"]'; Failure='scabbard not checked' },
    @{ Name='loot-weapon-scanned'; Path=$check; Property='CheckSource';
       Find=$rootCompare; Replace=')'; Failure='weapon carried as loot not checked' },
    @{ Name='weapon-slot-ignores-case'; Path=$check; Property='CheckSource';
       Find='|| Array.IndexOf(WeaponSlots, item.SlotId) < 0';
       Replace='|| !WeaponSlots.Contains(item.SlotId, StringComparer.OrdinalIgnoreCase)'; Failure='weapon slot id is exact' },
    @{ Name='root-id-compared-with-case'; Path=$check; Property='CheckSource';
       Find=$rootCompare; Replace='|| !string.Equals(item.ParentId, rootId, StringComparison.Ordinal))';
       Failure='equipment root id compares without case' },
    # ---- what counts as its magazine
    @{ Name='any-magazine-counts'; Path=$check; Property='CheckSource';
       Find='&& string.Equals(item.ParentId, weaponId, StringComparison.OrdinalIgnoreCase))'; Replace=')';
       Failure='magazine of another weapon does not count' },
    @{ Name='magazine-parent-compared-with-case'; Path=$check; Property='CheckSource';
       Find='&& string.Equals(item.ParentId, weaponId, StringComparison.OrdinalIgnoreCase))';
       Replace='&& string.Equals(item.ParentId, weaponId, StringComparison.Ordinal))';
       Failure='magazine parent id compares without case' },
    @{ Name='magazine-slot-ignores-case'; Path=$check; Property='CheckSource';
       Find='&& item.SlotId == MagazineSlot';
       Replace='&& string.Equals(item.SlotId, MagazineSlot, StringComparison.OrdinalIgnoreCase)'; Failure='magazine slot id is exact' },
    # ---- input that cannot be read
    @{ Name='null-element-read'; Path=$check; Property='CheckSource';
       Find='if (item?.SlotId == null'; Replace='if (item!.SlotId == null'; Failure='null element tolerated' },
    @{ Name='unknown-template-named'; Path=$check; Property='CheckSource';
       Find='if (weapon == null || !NeedsMagazine(weapon))'; Replace='if (weapon != null && !NeedsMagazine(weapon))';
       Failure='unknown template finds nothing' },
    # ---- the line and the counter
    @{ Name='line-loses-the-bot'; Path=$check; Property='CheckSource';
       Find="'{nickname}' ({role}, level {level})"; Replace='({role}, level {level})'; Failure='line names bot weapon slot and raid' },
    @{ Name='line-loses-the-weapon-id'; Path=$check; Property='CheckSource';
       Find='({finding.Weapon.Template})'; Replace='({finding.Weapon.Id})'; Failure='line names bot weapon slot and raid' },
    @{ Name='raids-share-one-count'; Path=$check; Property='CheckSource';
       Find='string key = raid ?? string.Empty;'; Replace='string key = string.Empty;';
       Failure='the next raid starts again' },
    @{ Name='one-raid-forgets-the-other'; Path=$check; Property='CheckSource';
       Find='internal const int RaidsKept = 8;'; Replace='internal const int RaidsKept = 1;';
       Failure='two raids at once are counted apart' },
    @{ Name='old-raids-never-forgotten'; Path=$check; Property='CheckSource';
       Find='if (_order.Count >= RaidsKept)'; Replace='if (_order.Count < 0)';
       Failure='old raids are forgotten' },
    # ---- the patch: when it looks at a bot at all
    @{ Name='gate-answer-ignored'; Path=$patch; Property='PatchSource';
       Find='out var mode, out var raid) != true)'; Replace='out var mode, out var raid) == null)';
       Failure='outside the live raid the bot is not looked at' },
    @{ Name='own-profile-checked'; Path=$patch; Property='PatchSource';
       Find='if (__result.Id == sessionId || botGenerationDetails.IsPlayerScav'; Replace='if (botGenerationDetails.IsPlayerScav';
       Failure="the player's own profile is not a bot" },
    @{ Name='player-scav-checked'; Path=$patch; Property='PatchSource';
       Find='__result.Id == sessionId || botGenerationDetails.IsPlayerScav ||'; Replace='__result.Id == sessionId ||';
       Failure='a player scav is not a bot' },
    @{ Name='bot-rewritten'; Path=$patch; Property='PatchSource';
       Find='var inventory = __result.Inventory;';
       Replace='var inventory = __result.Inventory; if (__result.Info != null) __result.Info.Nickname = "renamed";';
       Failure='live raid names the bot once as a Warning' },
    # An id is invisible to a plain JSON comparison (every MongoId serializes alike there): the comparison is by text.
    @{ Name='bot-item-rewritten'; Path=$patch; Property='PatchSource';
       Find='foreach (var finding in found)';
       Replace='inventory.Items[0] = inventory.Items[0] with { Template = inventory.Items[^1].Template }; foreach (var finding in found)';
       Failure='the bot that leaves is the bot that came' },
    # ---- what it writes
    @{ Name='role-from-the-request-only'; Path=$patch; Property='PatchSource';
       Find='__result.Info?.Settings?.Role ?? botGenerationDetails.Role,'; Replace='botGenerationDetails.Role,';
       Failure='live raid names the bot once as a Warning' },
    @{ Name='no-role-fallback'; Path=$patch; Property='PatchSource';
       Find='__result.Info?.Settings?.Role ?? botGenerationDetails.Role,'; Replace='__result.Info?.Settings?.Role,';
       Failure='role falls back to the request' },
    @{ Name='cap-off'; Path=$patch; Property='PatchSource';
       Find='if (number <= ArenaBotWeaponMagazineCheck.ReportLimiter.FullLines)'; Replace='if (number > 0)';
       Failure='a raid lists twenty-five as Warnings' },
    @{ Name='overflow-not-said'; Path=$patch; Property='PatchSource';
       Find=$overflow; Replace='if (number < 0)'; Failure='the overflow is said once' },
    @{ Name='overflow-said-every-time'; Path=$patch; Property='PatchSource';
       Find=$overflow; Replace='if (number > ArenaBotWeaponMagazineCheck.ReportLimiter.FullLines)'; Failure='the overflow is said once' },
    @{ Name='later-ones-dropped'; Path=$patch; Property='PatchSource';
       Find='                ArenaContext.Logger?.Debug(line);'; Replace='                _ = line;';
       Failure='later ones are written at Debug' },
    # ---- a failure
    @{ Name='failure-listed-every-time'; Path=$patch; Property='PatchSource';
       Find='if (Interlocked.Exchange(ref _failed, 1) == 0)'; Replace='if (Interlocked.Exchange(ref _failed, 1) >= 0)';
       Failure='a failure costs one Warning and no bot' },
    @{ Name='failure-escapes'; Path=$patch; Property='PatchSource';
       Find='catch (Exception ex)'; Replace='catch (Exception ex) when (ex is not InvalidOperationException)';
       Failure='a failure costs one Warning and no bot' },
    @{ Name='logger-failure-escapes'; Path=$patch; Property='PatchSource';
       Find='catch (Exception)'; Replace='catch (NotSupportedException)';
       Failure='a logger that throws costs no bot' }
)

Push-Location $repo
try {
    Test-ArenaSourceFaults -Project (Join-Path $PSScriptRoot 'BotWeaponMagazineChecks.csproj') `
        -Token 'ARENA_BOT_WEAPON_MAGAZINE_PRODUCTION_PASSED' -Properties @() -Faults $faults -RequireSingleSite

    # The xunit side: the same rule and patch against the real session service (the gate: exact session and map,
    # every mode, a stale raid) and the installed database. The data test skips itself without a database:
    # Assert-ArenaTestRun tolerates no such skip. The test project builds the server, whose deploy target writes
    # the live user/mods unless the no-deploy targets and a sentinel that must not exist are passed.
    $results = Join-Path $repo ('artifacts/bot-weapon-magazine-checks/' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path $results -Force | Out-Null
    $sentinel = Join-Path $repo 'artifacts/bot-weapon-magazine-must-not-deploy'
    if (Test-Path -LiteralPath $sentinel) { throw 'The no-deploy sentinel must not exist.' }
    dotnet test (Join-Path $repo 'ArenaMode.Tests/ArenaMode.Tests.csproj') -c Release --nologo -v:minimal `
        --filter 'FullyQualifiedName~ArenaBotWeaponMagazineCheckTests' `
        "-p:CustomAfterMicrosoftCommonTargets=$repo/tools/AirPitChecks/NoDeploy.targets" "-p:SPTUserMods=$sentinel" `
        --logger 'trx;LogFileName=bot-weapon-magazine.trx' --results-directory $results
    if ($LASTEXITCODE -ne 0) { throw "Bot weapon magazine xunit tests failed (exit $LASTEXITCODE)." }
    $run = Assert-ArenaTestRun (Join-Path $results 'bot-weapon-magazine.trx') -RequireFamilies `
        'OnTheInstalledDatabaseTheRuleSplitsTheWeaponsBySlotAndNeverNamesABarrelLoader',
        'EveryLiveArenaRaidNamesTheBotOnceAsAWarning', 'OutsideTheLiveArenaRaidOfThisSessionAndMapTheBotIsNotLookedAt',
        'TheLiveRaidGateAnswersOnlyForTheExactSessionAndMapAndKeysEachRaid',
        'ARaidListsTwentyFiveThenSaysSoOnceAndTheNextRaidStartsAgain', 'AFailureCostsOneWarningPerServerStartAndNoBot',
        'RaidsAreCountedApartAndOnlyTheLastOnesAreRemembered', 'ALoggerThatThrowsCostsNoBot'
    "ARENA_BOT_WEAPON_MAGAZINE_XUNIT total=$($run.Total) passed=$($run.Passed) skipped=$($run.Skipped)"
    'ARENA_BOT_WEAPON_MAGAZINE_CHECKS_PASSED'
}
finally { Pop-Location }
