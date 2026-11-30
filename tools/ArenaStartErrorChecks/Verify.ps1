param()
$ErrorActionPreference = 'Stop'
$repo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$project = Join-Path $PSScriptRoot 'ArenaStartErrorChecks.csproj'
$source = Join-Path $repo 'ArenaMode.Client/Session'
$run = Join-Path $PSScriptRoot ('artifacts/' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $run -Force | Out-Null
$files = @('ArenaServerClient.cs', 'ArenaLocalRaidStartedPatch.cs', 'ArenaPostRaidSettleWait.cs')
$original = @{}
$hashes = @{}
foreach ($file in $files) {
    $original[$file] = [IO.File]::ReadAllText((Join-Path $source $file)).Replace("`r`n", "`n")
    $hashes[$file] = (Get-FileHash -LiteralPath (Join-Path $source $file)).Hash
}
function Check([string]$name, [string]$file = '', [string]$find = '', [string]$replace = '', [string]$expected = '') {
    $copy = Join-Path $run $name
    New-Item -ItemType Directory -Path $copy | Out-Null
    foreach ($item in $files) {
        $text = $original[$item]
        if ($item -eq $file) {
            if ([regex]::Matches($text, [regex]::Escape($find)).Count -ne 1) { throw "Ambiguous or absent mutation anchor: $name" }
            $text = $text.Replace($find, $replace)
        }
        [IO.File]::WriteAllText((Join-Path $copy $item), $text)
    }
    $log = Join-Path $copy 'result.log'
    & dotnet run --project $project -c Release --no-restore --disable-build-servers -p:UseSharedCompilation=false `
        "-p:ProductionServerClientSource=$(Join-Path $copy 'ArenaServerClient.cs')" `
        "-p:ProductionLocalStartSource=$(Join-Path $copy 'ArenaLocalRaidStartedPatch.cs')" `
        "-p:ProductionSettleWaitSource=$(Join-Path $copy 'ArenaPostRaidSettleWait.cs')" *> $log
    $code = $LASTEXITCODE
    $output = Get-Content -LiteralPath $log -Raw
    if ($expected) {
        if ($code -eq 0 -or $output -match 'error (CS|MSB|NETSDK)\d+' -or !$output.Contains('ASSERT: ' + $expected)) {
            throw "Negative control $name did not fail the expected behavioral assertion: $log`n$output"
        }
        Write-Output "ARENA_START_ERROR_MUTANT_REJECTED: $name"
    } elseif ($code -ne 0 -or !$output.Contains('ARENA_START_ERROR_CHECKS_PASSED')) {
        throw "Production checks failed: $log`n$output"
    } else { Write-Output $output.Trim() }
}
if (!(Test-Path (Join-Path $PSScriptRoot 'obj/project.assets.json'))) {
    & dotnet restore $project --disable-build-servers -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { throw 'Harness restore failed' }
}
Check 'baseline'
Check 'lost-server-reason' 'ArenaServerClient.cs' 'failureReason = parsed["reason"].Value<string>().Trim();' 'failureReason = "The server did not arm Arena profile protection.";' 'exact server reason reaches caller'
Check 'duplicated-wrapper' 'ArenaLocalRaidStartedPatch.cs' '"Arena start cancelled to protect your profile.", ex)' '"Arena start cancelled to protect your profile. " + ex.Message, ex)' 'wrapper contains context only'
Check 'discarded-cause' 'ArenaLocalRaidStartedPatch.cs' '"Arena start cancelled to protect your profile.", ex)' '"Arena start cancelled to protect your profile.")' 'original failure retained as inner cause'
Check 'discarded-uncertainty' 'ArenaServerClient.cs' "if (!ok)`n            {" "if (!ok)`n            {`n                HasPendingArm = false;" 'refusal retains uncertain exact arm'
Check 'stale-success-reason' 'ArenaServerClient.cs' 'else failureReason = null;' 'else failureReason = "stale refusal";' 'successful start has no failure reason'
Check 'skipped-cancellation' 'ArenaLocalRaidStartedPatch.cs' "if (ArenaServerClient.HasPendingArm)`n                ArenaServerClient.PostRaidCancel(startFailed: true);`n            // GamePrepare" "// MUTANT: do not settle the failed start.`n            // GamePrepare" 'failure cleans compatibility and cancels exact failed-start token'
$colaPrepare = 'Compat.ArenaTarkovaColaCompat.PrepareRaid(__instance.Profile.Id, requestedMode, ArenaSession.ArmEpoch);'
Check 'skipped-cola-prepare' 'ArenaLocalRaidStartedPatch.cs' $colaPrepare '// MUTANT: skip accepted Cola preparation.' 'Cola preparation follows exact server acknowledgement'
Check 'wrong-cola-profile' 'ArenaLocalRaidStartedPatch.cs' $colaPrepare 'Compat.ArenaTarkovaColaCompat.PrepareRaid("wrong-profile", requestedMode, ArenaSession.ArmEpoch);' 'Cola accepted arm uses the exact backend profile'
Check 'wrong-cola-mode' 'ArenaLocalRaidStartedPatch.cs' $colaPrepare 'Compat.ArenaTarkovaColaCompat.PrepareRaid(__instance.Profile.Id, "tactical", ArenaSession.ArmEpoch);' 'Cola accepted arm uses the frozen requested mode'
Check 'stale-cola-epoch' 'ArenaLocalRaidStartedPatch.cs' $colaPrepare 'Compat.ArenaTarkovaColaCompat.PrepareRaid(__instance.Profile.Id, requestedMode, ArenaSession.ArmEpoch - 1);' 'Cola accepted arm uses the current accepted epoch'
Check 'skipped-cola-failure-cleanup' 'ArenaLocalRaidStartedPatch.cs' 'ArenaSession.ClearArmed("arena negotiation failed");' '// MUTANT: leave the accepted Arena lease armed.' 'Cola failure after acceptance cancels its exact arm and clears lease'
# The PitFireTeam post-raid settle wait (docs/reviews/PFT-SETTLE-WAIT-20261130.md).
$settlePlan = 'Plan(ArenaServerClient.PostRaidSettleRemainingMs, settlePass,'
Check 'settle-uncapped' 'ArenaPostRaidSettleWait.cs' "if (total > CapMs)`n            return null;" '// MUTANT: no cap on the wait.' 'a window beyond the cap is not waited for: today''s refusal follows immediately'
Check 'settle-waits-on-ordinary-raid' 'ArenaLocalRaidStartedPatch.cs' "ArenaServerClient.BindOrdinaryNativeStartIdentity(settings);`n                return true;" "ArenaServerClient.BindOrdinaryNativeStartIdentity(settings);`n                var ordinaryWait = ArenaPostRaidSettleWait.Plan(ArenaServerClient.PostRaidSettleRemainingMs, settlePass, false, false, false);`n                if (ordinaryWait.HasValue)`n                {`n                    __result = ArenaPostRaidSettleWait.WaitThenStartAsync(ordinaryWait.Value, () => false, settings, () => __instance.LocalRaidStarted(settings), () => new InvalidOperationException(""x""));`n                    return false;`n                }`n                return true;" 'an ordinary raid never waits and adds no request'
Check 'settle-arms-during-window' 'ArenaLocalRaidStartedPatch.cs' "() => SettleWaitCancelled(epoch));`n                return false;" '() => SettleWaitCancelled(epoch));' 'an Arena start inside the window waits asynchronously instead of running the start'
Check 'settle-endless-reentry' 'ArenaLocalRaidStartedPatch.cs' $settlePlan 'Plan(ArenaServerClient.PostRaidSettleRemainingMs, false,' 'a wait that ends in the server''s refusal shows today''s refusal text'
Check 'settle-plan-ignores-second-pass' 'ArenaPostRaidSettleWait.cs' 'if (secondPass || pendingArm' 'if (pendingArm' 'a wait that ends in the server''s refusal shows today''s refusal text'
Check 'settle-one-pass-never-marked' 'ArenaPostRaidSettleWait.cs' 'internal static void AllowOnePass(object settings) => Volatile.Write(ref _onePass, settings);' 'internal static void AllowOnePass(object settings) { }' 'a wait that ends in the server''s refusal shows today''s refusal text'
Check 'settle-swallows-cancel' 'ArenaLocalRaidStartedPatch.cs' 'return !ArenaPostRaidSettleWait.IsCurrent(epoch) || !ArenaMenuSelection.IsSelected || !InGameStatus.InRaid;' 'return false;' 'an aborted wait ends the start task with a cancellation'
Check 'settle-not-superseded' 'ArenaLocalRaidStartedPatch.cs' "if (!settlePass)`n            ArenaPostRaidSettleWait.Supersede();" '// MUTANT: a newer negotiation does not end the wait.' 'a wait superseded by a newer negotiation ends without a second start (no double start)'
Check 'settle-superseded-wait-clobbers' 'ArenaLocalRaidStartedPatch.cs' 'if (ArenaPostRaidSettleWait.IsCurrent(epoch))' 'if (true)' 'the superseded wait leaves the newer negotiation''s arm, flag and tokens alone'
Check 'settle-ping-zero-offered' 'ArenaServerClient.cs' 'raw > 0 && raw <= int.MaxValue' 'raw >= 0 && raw <= int.MaxValue' 'a ping without a usable post-raid member offers no wait: {"version":"test","postRaidSettleMs":0}'
Check 'settle-ping-overflow' 'ArenaServerClient.cs' 'raw > 0 && raw <= int.MaxValue' 'raw > 0' 'a ping without a usable post-raid member offers no wait: {"version":"test","postRaidSettleMs":3000000000}'
foreach ($file in $files) {
    if ((Get-FileHash -LiteralPath (Join-Path $source $file)).Hash -ne $hashes[$file]) { throw "Production source changed during verification: $file" }
}
Write-Output "ARENA_START_ERROR_CHECKS_PASSED; baseline assertions reported above; 22 compiled negative controls; evidence: $run"
