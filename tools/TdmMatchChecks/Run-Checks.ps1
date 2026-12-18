$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../Invoke-ArenaSourceChecks.ps1')
$arenaRepo = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$arenaProject = Join-Path $PSScriptRoot 'TdmMatchChecks.csproj'
$arenaEvidence = Join-Path $arenaRepo ('artifacts/tdm-match-checks/' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($arenaEvidence) | Out-Null
$arenaSources = @('TeamDeathmatchMatchPolicy.cs', 'TdmMatchExit.cs') | ForEach-Object {
    Join-Path $arenaRepo ('ArenaMode.Client/Modes/' + $_)
}
$arenaSources += Join-Path $arenaRepo 'ArenaMode.Client/Respawn/ArenaRespawnDriver.cs'
$arenaSourceHashes = @{}
foreach ($path in $arenaSources) { $arenaSourceHashes[$path] = (Get-FileHash -LiteralPath $path).Hash }
$arenaSourceHashes | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $arenaEvidence 'production-sources.json')
$arenaGuards = Join-Path $arenaEvidence 'RespawnGuards.cs'
& (Join-Path $PSScriptRoot 'Extract-RespawnGuards.ps1') -OutputPath $arenaGuards
$policy = Join-Path $arenaRepo 'ArenaMode.Client/Modes/TeamDeathmatchMatchPolicy.cs'
$exit = Join-Path $arenaRepo 'ArenaMode.Client/Modes/TdmMatchExit.cs'
$driver = Join-Path $arenaRepo 'ArenaMode.Client/Respawn/ArenaRespawnDriver.cs'
$mutants = @(
    @{Name='StaleRespawnGame';Path=$driver;Property='DriverSource';From='&& ReferenceEquals(Comfort.Common.Singleton<AbstractGame>.Instance, game)';To='';Failure='detached respawn continuation requires the exact current game and world 0'},
    @{Name='StaleRespawnWorld';Path=$driver;Property='DriverSource';From='&& ReferenceEquals(Comfort.Common.Singleton<GameWorld>.Instance, game.GameWorld)';To='';Failure='detached respawn continuation requires the exact current game and world 1'},
    @{Name='EquatorGenericFailure';Path=$driver;Property='DriverSource';From='if (Bots.ArenaTeamBoxRuntime.IsRequired)';To='if (false)';Failure='Equator body failure uses protected abort instead of generic death screen'},
    @{Name='EquatorArrivalBypass';Path=$driver;Property='DriverSource';From='if (!Bots.ArenaTeamBoxRuntime.ReleasePlayerReservation(respawned))';To='if (false)';Failure='Equator arrival is revalidated before kit and respawn subscribers'},
    @{Name='EquatorMissingBody';Path=$driver;Property='DriverSource';From='Modes.ArenaMatchService.ScheduleFailedStartAbort("Arena team-box player replacement did not return the exact local body.");';To='Plugin.ModLogger.LogWarning("missing body ignored");';Failure='Equator missing exact replacement aborts without publishing respawn'},
    @{Name='EarlyCountdown';Path=$policy;Property='PolicySource';From='if (now < _countdownEndsAt) return;';To='if (false) return;';Failure='replacement readiness requires complete new countdown'},
    @{Name='LostReadiness';Path=$policy;Property='PolicySource';From='if (!rosterReady) { Phase = TdmMatchPhase.Assembling; return; }';To='if (false) { Phase = TdmMatchPhase.Assembling; return; }';Failure='readiness loss resets countdown'},
    @{Name='TerminalMutation';Path=$policy;Property='PolicySource';From='|| Phase == TdmMatchPhase.Finished';To='';Failure='terminal result and scores immutable'},
    @{Name='EarlyKill';Path=$policy;Property='PolicySource';From='>= KillLimit';To='>= KillLimit - 1';Failure='kill limit boundary remains live until reached'},
    @{Name='WrongWinner';Path=$policy;Property='PolicySource';From='friendlyKills > opponentKills ? TdmMatchResult.Won';To='friendlyKills > opponentKills ? TdmMatchResult.Lost';Failure='kill target selects actual leading faction'},
    @{Name='DrawLost';Path=$policy;Property='PolicySource';From='TdmMatchResult.Lost : TdmMatchResult.Draw';To='TdmMatchResult.Lost : TdmMatchResult.Lost';Failure='time limit compares team kills and preserves draws'},
    # Issue 5 (2026-12-17): the played time at the time limit and the reward floor. StampArithmeticBack is the defect itself.
    @{Name='StampArithmeticBack';Path=$policy;Property='PolicySource';From='_finishedElapsed = timeReached ? TimeLimitSeconds : played;';To='_finishedElapsed = timeReached ? Math.Max(0f, (float)(StartedAt + TimeLimitSeconds) - StartedAt) : played;';Failure='a time-limit finish reads exactly the limit at any start time'},
    @{Name='FinishAtFrameTime';Path=$policy;Property='PolicySource';From='_finishedElapsed = timeReached ? TimeLimitSeconds : played;';To='_finishedElapsed = played;';Failure='a time-limit finish reads exactly the limit at any start time'},
    @{Name='LiveClockUncapped';Path=$policy;Property='PolicySource';From='return TimeLimitSeconds > 0 ? Math.Min(played, TimeLimitSeconds) : played;';To='return played;';Failure='the live clock never reads above the time limit'},
    @{Name='RewardFloorLost';Path=$policy;Property='PolicySource';From='=> Phase == TdmMatchPhase.Finished && TimedOut ? TimeLimitSeconds * 1000L : 0L;';To='=> 0L;';Failure='a time-limit finish asserts the full limit as the reward floor'},
    @{Name='RewardFloorIgnoresTimeout';Path=$policy;Property='PolicySource';From='&& TimedOut ? TimeLimitSeconds * 1000L : 0L;';To='? TimeLimitSeconds * 1000L : 0L;';Failure='a kill-limit finish before the deadline asserts no reward floor'},
    @{Name='TimeoutNotRecorded';Path=$policy;Property='PolicySource';From='TimedOut = timeReached;';To='TimedOut = false;';Failure='a time-limit finish asserts the full limit as the reward floor'},
    @{Name='RewardFloorOnKillLimit';Path=$policy;Property='PolicySource';From='TimedOut = timeReached;';To='TimedOut = true;';Failure='a kill-limit finish before the deadline asserts no reward floor'},
    @{Name='BothLimitsLoseTimeout';Path=$policy;Property='PolicySource';From='TimedOut = timeReached;';To='TimedOut = timeReached && !killsReached;';Failure='a kill limit reached in the update the clock expired still reports the full time'},
    @{Name='PipelineStop';Path=$exit;Property='ExitSource';From='|| PipelineRunning ||';To='||';Failure='unsafe exit excluded 0'},
    @{Name='MissingOwner';Path=$exit;Property='ExitSource';From='if (owner == null || local == null || !ReferenceEquals(owner.Player, local)';To='if (false';Failure='unsafe exit excluded 8'},
    @{Name='LostExactRaid';Path=$exit;Property='ExitSource';From='|| !ArenaSession.IsExactActiveRaid(game, world)';To='';Failure='unsafe exit excluded 4'},
    @{Name='StandDownEarly';Path=$exit;Property='ExitSource';From='if (!committed) ArenaRespawnDriver.StandDown = false;';To='';Failure='precommit error restores death interception'},
    @{Name='PausedStop';Path=$exit;Property='ExitSource';From='|| UnityEngine.Time.timeScale <= 0f';To='';Failure='unsafe exit excluded 14'},
    @{Name='ExitLeaseReset';Path=$exit;Property='ExitSource';From='internal static void Reset() => _exit = null;';To='internal static void Reset() { }';Failure='synchronous GameEnd cannot resurrect terminal lease'},
    @{Name='ExitLeaseEpoch';Path=$exit;Property='ExitSource';From='&& lease.Epoch == ArenaSession.ArmEpoch';To='';Failure='terminal lease exact scope epoch'},
    @{Name='ExitLeaseWorld';Path=$exit;Property='ExitSource';From='&& ReferenceEquals(lease.World, world)';To='';Failure='terminal lease exact scope captured-world'},
    @{Name='ExitLeaseCleanup';Path=$exit;Property='ExitSource';From='lease != null && ReferenceEquals(_exit, lease) && !IsNativeTeardown(game)';To='false';Failure='precommit error clears terminal lease'},
    @{Name='ExitLeasePremature';Path=$exit;Property='ExitSource';From='&& IsNativeTeardown(game);';To='&& true;';Failure='pending terminal lease never suppresses intro'},
    @{Name='ExitLeaseResult';Path=$exit;Property='ExitSource';From='&& IsNativeTeardown(game);';To='&& IsNativeTeardown(game) && ArenaMatchResult.OwnsRaid(ArenaMatchService.Current?.Mode);';Failure='lease exists inside committed Stop without current result'},
    @{Name='ExitLeaseFalseCommit';Path=$exit;Property='ExitSource';From='game.Status == GameStatus.Stopping || game.Status == GameStatus.Stopped';To='game.Status != GameStatus.Started';Failure='only native teardown releases terminal death hold Starting'},
    @{Name='TerminalFailureFallback';Path=$driver;Property='DriverSource';From='if (IsTerminalTdmHold)';To='if (false)';Failure='terminal factory failure cannot bypass safe-owner exit'},
    @{Name='TerminalDeathBypass';Path=$driver;Property='DriverSource';From='(IsRespawnInProgress || IsTerminalTdmHold)';To='IsRespawnInProgress';Failure='terminal death interception survives driver lease completion'},
    @{Name='HeldBlackScreen';Path=$driver;Property='DriverSource';From='&& (!IsTerminalTdmHold || RespawnEngineState.IsPipelineRunning)';To='';Failure='result display must not retain black screen for held death'},
    @{Name='TerminalPreloadRelease';Path=$driver;Property='DriverSource';From='while (IsTerminalTdmHold && IsSameActiveRaid(game, raidEpoch) && !StandDown)';To='while (false)';Failure='terminal preload continuation waits without entering engine'}
)
# Baseline, every mutant (side by side through the shared helper) and the unchanged sources again. A driver
# mutant reaches the program through the guards extracted from its copy, not through a property of its own.
$arenaExtractor = Join-Path $PSScriptRoot 'Extract-RespawnGuards.ps1'
$faults = foreach ($case in $mutants) {
    $fault = @{ Name = $case.Name; Path = $case.Path; Find = $case.From; Replace = $case.To; Failure = $case.Failure }
    if ($case.Property -eq 'DriverSource') {
        $fault.Prepare = {
            param($Copy, $Directory)
            $guardsCopy = Join-Path $Directory 'guards.cs'
            & $arenaExtractor -OutputPath $guardsCopy -DriverPath $Copy | Out-Null
            "-p:RespawnGuardSource=$guardsCopy"
        }
    }
    else { $fault.Property = $case.Property }
    $fault
}
Test-ArenaSourceFaults $arenaProject 'TDM_MATCH_POLICY_EXIT_PASSED' @("-p:RespawnGuardSource=$arenaGuards") @($faults) -FailurePrefix ''
foreach ($path in $arenaSources) {
    if ((Get-FileHash -LiteralPath $path).Hash -ne $arenaSourceHashes[$path]) { throw "Production source changed during checks: $path" }
}
Write-Output "Evidence: $arenaEvidence"
Write-Output 'TDM_MATCH_CHECKS_PASSED'
