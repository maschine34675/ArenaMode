$ErrorActionPreference='Stop'
. (Join-Path $PSScriptRoot '../Invoke-ArenaSourceChecks.ps1')
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$source=Join-Path $repo 'ArenaMode.Client/Session/RewardCaptureBuffer.cs'
# ArenaRewardCapture.cs needs the game's types, so the program pins its call sites as text (CaptureCallSites); a
# fault on it reaches the program through this variable.
$capture=Join-Path $repo 'ArenaMode.Client/Session/ArenaRewardCapture.cs'
$captureSource='ARENA_REWARD_CAPTURE_SOURCE'
# Issue 5 (2026-12-17): a round that ended on its time limit must reach the server with at least the full limit
# (its deadline rule is duration >= limit). The lower bound travels from the mode's reader through one line of the
# capture (pinned in the program); the readers do not compile offline either, so they are source anchors here. The
# Team Deathmatch rule itself is TeamDeathmatchMatchPolicy.RewardMinimumElapsedMilliseconds (tools/TdmMatchChecks
# and the xunit suite).
$readers=[IO.File]::ReadAllText((Join-Path $repo 'ArenaMode.Client/Modes/ArenaRewardModeState.cs'))
$teamReader=$readers.IndexOf('IsDomination ? ReadDominationRewardState() : new ArenaRewardModeState',[StringComparison]::Ordinal)
$teamFloor=$readers.IndexOf('MinimumElapsedMilliseconds = _rules?.RewardMinimumElapsedMilliseconds ?? 0',[StringComparison]::Ordinal)
$dominationReader=$readers.IndexOf('private ArenaRewardModeState ReadDominationRewardState()',[StringComparison]::Ordinal)
if($teamReader -lt 0 -or $teamFloor -le $teamReader -or $dominationReader -le $teamFloor) {
    throw 'Reward reader anchor missing: the Team Deathmatch reader no longer passes the policy floor of a time-limit finish.'
}
if(-not $readers.Contains('MinimumElapsedMilliseconds = !_objectiveEnabled && _rewardTimerExpired ? (long)Math.Round(_rewardRoundLimit * 1000d) : 0,')) {
    throw 'Reward reader anchor missing: the Tactical reader no longer passes the floor of a timer expiry.'
}
# A Tactical kill takes its sides from the roster (RewardCaptureBuffer.FixedRosterSide), so the reader has to name
# the local player and the followers as friendly and the five others as opponents.
foreach($anchor in @(
    'result.FixedRoster.Add((local, "Friendly"));',
    'if (_teamArena) foreach (var bot in _boundTeamFollowers) result.FixedRoster.Add((bot?.GetPlayer, "Friendly"));',
    'foreach (var bot in _teamArena ? (IReadOnlyList<BotOwner>)_boundTeamEnemies : _squad)',
    'result.FixedRoster.Add((bot?.GetPlayer, "Opponent"));')) {
    if(-not $readers.Contains($anchor)) { throw ('Reward reader anchor missing: the Tactical roster no longer names its sides: '+$anchor) }
}
$deadline='if (limitMilliseconds <= 0 || atMilliseconds < limitMilliseconds) return RewardDeathTiming.Keep;'
$late='return rule == "TeamElimination" && live ? RewardDeathTiming.AtLimit : RewardDeathTiming.Drop;'
$rosterSide='_actors.TryGetValue(body, out var actor) ? actor.Side : "Opponent";'
$rosterCall='else if (_match.Mode is TacticalMode) side = _buffer.FixedRosterSide(ArenaHitHistory.BodyId(player));'
$killGuard='if (!TryTimeDeath(live: true, out long at)) return;'
# The posthumous-kill rule of issue 2 (CreditedKiller), the deadline of a recorded death (TimeDeath, 2026-12-18) and
# the side of a body under Tactical's fixed roster (FixedRosterSide, 2026-12-18; the first of its faults is the
# defect itself), then the capture's call sites: each mutant must fail its named assertion.
$faults=@(
    @{Name='posthumous-credit-kept';Path=$source;Property='RewardBufferSource';
      Find='killer.HasValue && !aliveInWorld && !_actors.ContainsKey(killer.Value) ? null : killer';
      Replace='killer';Failure='Posthumous credit of an earlier life kept a killer'},
    @{Name='registered-unknown-dropped';Path=$source;Property='RewardBufferSource';
      Find='killer.HasValue && !aliveInWorld && !_actors.ContainsKey(killer.Value) ? null : killer';
      Replace='killer.HasValue && !_actors.ContainsKey(killer.Value) ? null : killer';Failure='A registered unknown killer was dropped (the defect detector)'},
    @{Name='known-dead-dropped';Path=$source;Property='RewardBufferSource';
      Find='killer.HasValue && !aliveInWorld && !_actors.ContainsKey(killer.Value) ? null : killer';
      Replace='killer.HasValue && !aliveInWorld ? null : killer';Failure='A known dead killer lost its credit'},
    @{Name='flag-inverted';Path=$source;Property='RewardBufferSource';
      Find='killer.HasValue && !aliveInWorld && !_actors.ContainsKey(killer.Value) ? null : killer';
      Replace='killer.HasValue && aliveInWorld && !_actors.ContainsKey(killer.Value) ? null : killer';Failure='Posthumous credit of an earlier life kept a killer'},
    @{Name='unknown-attacker-accepted';Path=$source;Property='RewardBufferSource';
      Find='|| killer.HasValue && !_actors.ContainsKey(killer.Value)';
      Replace='';Failure='Unknown attacker accepted'},
    @{Name='deadline-inclusive';Path=$source;Property='RewardBufferSource';Find=$deadline;
      Replace='if (limitMilliseconds <= 0 || atMilliseconds <= limitMilliseconds) return RewardDeathTiming.Keep;';
      Failure='A scoring round reported a death at or past its limit'},
    @{Name='deadline-one-millisecond-early';Path=$source;Property='RewardBufferSource';Find=$deadline;
      Replace='if (limitMilliseconds <= 0 || atMilliseconds < limitMilliseconds - 1) return RewardDeathTiming.Keep;';
      Failure='A scoring round lost a death before its limit'},
    @{Name='deadline-without-a-limit';Path=$source;Property='RewardBufferSource';Find=$deadline;
      Replace='if (atMilliseconds < limitMilliseconds) return RewardDeathTiming.Keep;';
      Failure='A round without a limit lost a death'},
    @{Name='late-scoring-death-moved';Path=$source;Property='RewardBufferSource';Find=$late;
      Replace='return live ? RewardDeathTiming.AtLimit : RewardDeathTiming.Drop;';
      Failure='A scoring round reported a death at or past its limit'},
    @{Name='late-survivor-death-dropped';Path=$source;Property='RewardBufferSource';Find=$late;
      Replace='return RewardDeathTiming.Drop;';
      Failure='A body that died in the running team round was reported as a survivor'},
    @{Name='late-survivor-death-kept';Path=$source;Property='RewardBufferSource';Find=$late;
      Replace='return rule == "TeamElimination" && live ? RewardDeathTiming.Keep : RewardDeathTiming.Drop;';
      Failure='A team death kept a time past the limit'},
    @{Name='post-result-survivor-death-counted';Path=$source;Property='RewardBufferSource';Find=$late;
      Replace='return rule == "TeamElimination" ? RewardDeathTiming.AtLimit : RewardDeathTiming.Drop;';
      Failure='A death after the team result was reported'},
    @{Name='follower-is-an-opponent-in-a-kill';Path=$source;Property='RewardBufferSource';Find=$rosterSide;
      Replace='"Opponent";';Failure="A follower's kill voided the run"},
    @{Name='body-outside-the-roster-is-friendly';Path=$source;Property='RewardBufferSource';Find=$rosterSide;
      Replace='_actors.TryGetValue(body, out var actor) ? actor.Side : "Friendly";';Failure='A body outside the roster was not an opponent'},
    @{Name='changed-side-accepted';Path=$source;Property='RewardBufferSource';
      Find='if (actor.ParticipantId != participant || actor.Side != side) Invalidate();';
      Replace='if (actor.ParticipantId != participant) Invalidate();';Failure='A physical body changed affiliation'},
    @{Name='tactical-kill-without-the-roster-side';Path=$capture;Environment=$captureSource;Find=$rosterCall;
      Replace='';Failure='A Tactical kill no longer takes the side from the roster'},
    @{Name='roster-registered-without-its-sides';Path=$capture;Environment=$captureSource;
      Find='Register(actor.Player, actor.Side, true);';Replace='Register(actor.Player, null, true);';
      Failure='A Tactical kill no longer takes the side from the roster'},
    @{Name='own-death-credit-from-the-report';Path=$capture;Environment=$captureSource;
      Find='CreditedKiller(kill, AliveInWorld(kill.KillerBodyId))';Replace='CreditedKiller(kill, true)';
      Failure='A kill no longer takes its credit from the living bodies'},
    @{Name='time-limit-floor-removed';Path=$capture;Environment=$captureSource;
      Find='_buffer.Advance(Math.Max(Milliseconds(_activeSeconds), state.MinimumElapsedMilliseconds));';
      Replace='_buffer.Advance(Milliseconds(_activeSeconds));';Failure='The observation lost the lower bound of a time-limit finish'},
    @{Name='fallback-without-deadline';Path=$capture;Environment=$captureSource;
      Find='else if (TryTimeDeath(pending.Value.Live, out long at)) _buffer.Death(pending.Key, null, "Environment", at);';
      Replace='else _buffer.Death(pending.Key, null, "Environment", _buffer.Current.ObservedDurationMilliseconds);';
      Failure='A death without a kill report no longer obeys the deadline'},
    @{Name='own-death-after-the-result-without-deadline';Path=$capture;Environment=$captureSource;
      Find='if (TryTimeDeath(live: false, out long lastAt))';
      Replace='long lastAt = _buffer.Current.ObservedDurationMilliseconds;';Failure='The own death after the result no longer obeys the deadline'},
    @{Name='own-death-after-the-result-as-live';Path=$capture;Environment=$captureSource;
      Find='TryTimeDeath(live: false, out long lastAt)';Replace='TryTimeDeath(live: true, out long lastAt)';
      Failure='The own death after the result no longer obeys the deadline'},
    @{Name='late-kill-dropped-under-every-rule';Path=$capture;Environment=$captureSource;Find=$killGuard;
      Replace='long at = round.ObservedDurationMilliseconds; if (_selection.TimeLimitMilliseconds > 0 && at >= _selection.TimeLimitMilliseconds) return;';
      Failure='A kill no longer obeys the deadline'},
    @{Name='kill-deadline-commented-out';Path=$capture;Environment=$captureSource;Find=$killGuard;
      Replace='// '+$killGuard+"`n"+'            long at = round.ObservedDurationMilliseconds;';
      Failure='A kill no longer obeys the deadline'},
    @{Name='late-kill-gets-its-own-time-back';Path=$capture;Environment=$captureSource;Find=$killGuard;
      Replace=$killGuard+' at = round.ObservedDurationMilliseconds;';
      Failure='A kill no longer obeys the deadline'},
    @{Name='kill-on-a-stale-clock';Path=$capture;Environment=$captureSource;Find="Observe();`n            var round = _buffer.Current;";
      Replace='var round = _buffer.Current;';
      Failure='A kill no longer obeys the deadline'},
    @{Name='late-team-death-not-moved';Path=$capture;Environment=$captureSource;Find='case RewardDeathTiming.AtLimit: at = _selection.TimeLimitMilliseconds; return true;';
      Replace='case RewardDeathTiming.AtLimit: return true;';
      Failure='The capture no longer turns the deadline rule into the recorded time'},
    @{Name='late-give-up-dropped';Path=$capture;Environment=$captureSource;
      Find='{ Invalidate("a give-up was captured at or past the time limit"); return; }';Replace='return;';
      Failure='A give-up past the deadline no longer voids the run'},
    @{Name='local-notice-claims-a-running-round';Path=$capture;Environment=$captureSource;Find='QueueDeath(player, administrative: false, live: false);';
      Replace='QueueDeath(player, administrative: false, live: true);';
      Failure='A queued death no longer knows whether its round was running'},
    @{Name='later-notice-ends-the-round';Path=$capture;Environment=$captureSource;Find='live |= PendingDeaths.TryGetValue(body, out var queued) && queued.Round == _buffer.Current.Number && queued.Live;';
      Replace='';
      Failure='A queued death no longer knows whether its round was running'},
    @{Name='round-state-not-read-before-the-death';Path=$capture;Environment=$captureSource;Find='try { __state = ArenaRewardModeState.Read(_match.Mode).Active; }';
      Replace='try { __state = true; }';
      Failure='A queued death no longer knows whether its round was running'},
    @{Name='fifth-death-path';Path=$capture;Environment=$captureSource;
      Find='    internal static void OnRaidEnded()';
      Replace='    private static void Unchecked(long body) => _buffer.Death(body, null, "Environment", 0);'+"`n"+'    internal static void OnRaidEnded()';
      Failure='A death is recorded on a path these checks do not know'}
)
Test-ArenaSourceFaults (Join-Path $PSScriptRoot 'RewardClientChecks.csproj') 'REWARD_CLIENT_CHECKS passed=' @() $faults
Write-Output 'REWARD_CLIENT_CHECKS_VERIFIED'
