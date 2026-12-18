$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../Invoke-ArenaSourceChecks.ps1')
$source = (Resolve-Path (Join-Path $PSScriptRoot '../../ArenaMode.Client/Modes/DominationPolicy.cs')).Path
$faults = @(
    @{ Name='empty-point-set'; Find='pointCount < 1'; Replace='pointCount < 0'; Failure='invalid point count' },
    @{ Name='unbounded-point-set'; Find='pointCount > MaximumPointCount'; Replace='false'; Failure='invalid point count' },
    @{ Name='contested-keeps-scoring'; Find='if (!contested)'; Replace='if (true)'; Failure='contested points pause income' },
    @{ Name='empty-owner-stops-scoring'; Find='Income(point.OwnerUsec.Value, deltaSeconds, ref usecIncome, ref bearIncome);'; Replace='Income(point.OwnerUsec.Value, 0d, ref usecIncome, ref bearIncome);'; Failure='empty owned points earn income' },
    @{ Name='crowd-capture-boost'; Find='point.Progress + direction * deltaSeconds / _captureSeconds'; Replace='point.Progress + direction * deltaSeconds * (current.Usec + current.Bear) / _captureSeconds'; Failure='headcount does not accelerate progress' },
    @{ Name='no-neutralization'; Find='point.OwnerUsec = null;'; Replace='{ /* owner never neutralizes */ }'; Failure='enemy first neutralizes' },
    @{ Name='attacker-earns-before-capture'; Find='ownedAtStart ? deltaSeconds : Math.Max(0d, deltaSeconds - captureIn)'; Replace='(ownedAtStart || (point.OwnerUsec.HasValue && point.OwnerUsec.Value != usec)) ? deltaSeconds : Math.Max(0d, deltaSeconds - captureIn)'; Failure='enemy presence stops old owner income' },
    @{ Name='capture-pays-retroactively'; Find='ownedAtStart ? deltaSeconds : Math.Max(0d, deltaSeconds - captureIn)'; Replace='ownedAtStart ? deltaSeconds : (point.OwnerUsec == usec ? deltaSeconds : 0d)'; Failure='capture interval never pays retroactively' },
    @{ Name='no-post-capture-remainder'; Find='ownedAtStart ? deltaSeconds : Math.Max(0d, deltaSeconds - captureIn)'; Replace='ownedAtStart ? deltaSeconds : 0d'; Failure='only actual post-capture remainder pays' },
    @{ Name='instant-capture'; Find='if (deltaSeconds + RoundingTolerance >= captureIn)'; Replace='if (true)'; Failure='USEC captures forward' },
    @{ Name='empty-loses-ownership'; Find='Income(point.OwnerUsec.Value, deltaSeconds, ref usecIncome, ref bearIncome);'; Replace='point.OwnerUsec = null;'; Failure='empty owned points earn income' },
    @{ Name='score-rounding-lost'; Find='Math.Floor(seconds + RoundingTolerance)'; Replace='Math.Floor(seconds)'; Failure='float partition preserves whole-second income' },
    @{ Name='unbounded-time'; Find='deltaSeconds > MaxStepSeconds'; Replace='false'; Failure='invalid time rejected' },
    @{ Name='non-atomic-sample-publish'; Find='_sample[i] = current;'; Replace='_sample[i] = current; _views[i] = new DominationPointState(null, 0f, current);'; Failure='invalid sample cannot partially mutate points or score' },
    @{ Name='reversed-score-factions'; Find='if (usec) usecIncome += seconds; else bearIncome += seconds;'; Replace='if (usec) bearIncome += seconds; else usecIncome += seconds;'; Failure='friendly recapture keeps owned income' },
    @{ Name='no-analytic-cap'; Find='double duration = Math.Min(deltaSeconds, Math.Min(usecCrossing, bearCrossing));'; Replace='double duration = deltaSeconds;'; Failure='analytic cap stops at first income crossing' },
    @{ Name='cap-forgets-fractions'; Find='scoreLimit - _usecSeconds'; Replace='scoreLimit - UsecScore'; Failure='cap includes prior fractional holding income' },
    @{ Name='cap-counts-contested'; Find='if (current.Usec > 0 && current.Bear > 0) continue;'; Replace='if (false) continue;'; Failure='cap excludes hostile and contested owner income' },
    @{ Name='cap-forgets-earlier-income'; Find='remaining -= intervalIncome;'; Replace='remaining -= 0d;'; Failure='staggered capture changes scoring slope at completion' }
)
foreach ($fault in $faults) { $fault.Path = $source; $fault.Property = 'PolicySource' }
$matchSource = (Resolve-Path (Join-Path $PSScriptRoot '../../ArenaMode.Client/Modes/DominationMatchPolicy.cs')).Path
$matchFaults = @(
    @{ Name='ignored-authored-point-count'; Find='_objectives = new DominationPolicy(pointCount);'; Replace='_objectives = new DominationPolicy();'; Failure='match rejects invalid point count through shared policy bound' },
    @{ Name='forced-three-live-points'; Find='_objectives = new DominationPolicy(pointCount);'; Replace='_objectives = new DominationPolicy(pointCount == 1 ? 3 : pointCount);'; Failure='constructor freezes requested objective count' },
    @{ Name='single-point-fast-capture'; Find='_objectives = new DominationPolicy(pointCount);'; Replace='_objectives = new DominationPolicy(pointCount, pointCount == 1 ? 1f : 5f);'; Failure='authored counts retain full neutral capture duration' },
    @{ Name='single-point-tripled-score-limit'; Find='_objectives.AdvanceUntilScoreLimit(duration, occupancy, ScoreLimit)'; Replace='_objectives.AdvanceUntilScoreLimit(duration, occupancy, _objectives.Points.Count == 1 ? ScoreLimit * 3 : ScoreLimit)'; Failure='authored count reaches the unscaled score limit exactly' },
    @{ Name='countdown-released-early'; Find='if (now < _countdownEndsAt) return;'; Replace='if (false) return;'; Failure='countdown does not capture' },
    @{ Name='readiness-loss-ignored'; Find='if (!rosterReady) { Phase = TdmMatchPhase.Assembling; return; }'; Replace='if (false) { Phase = TdmMatchPhase.Assembling; return; }'; Failure='lost readiness cancels countdown' },
    @{ Name='pre-live-time-charged'; Find='_lastAdvancedAt = now;'; Replace='_lastAdvancedAt = _countdownEndsAt;'; Failure='live capture consumes full duration before scoring' },
    @{ Name='deadline-not-clipped'; Find='double end = Math.Min(now, deadline);'; Replace='double end = now;'; Failure='deadline clips capture and income before result' },
    @{ Name='terminal-not-frozen'; Find='Phase != TdmMatchPhase.Live || !ValidTime(now)'; Replace='(Phase != TdmMatchPhase.Live && Phase != TdmMatchPhase.Finished) || !ValidTime(now)'; Failure='terminal state and local result cannot change' },
    @{ Name='clock-integrated-twice'; Find='double duration = end - _lastAdvancedAt;'; Replace='double duration = end - StartedAt;'; Failure='live scores map to selected local faction' },
    @{ Name='gap-not-rebased'; Find='_lastAdvancedAt = end;'; Replace='_lastAdvancedAt += DominationPolicy.MaxStepSeconds;'; Failure='sampling resumes from rebased time after long gap' },
    @{ Name='local-faction-reversed'; Find='_localUsec = localUsec;'; Replace='_localUsec = !localUsec;'; Failure='live scores map to selected local faction' },
    # 2026-12-18, the result time at the time limit (issue 5's defect, found in Team Deathmatch). finish-stamp-arithmetic
    # is the defect itself: the finish read back from the float32 stamp of the deadline.
    @{ Name='finish-stamp-arithmetic'; Find='_finishedElapsed = scoreReached ? (float)(when - StartedAt) : TimeLimitSeconds;'; Replace='_finishedElapsed = Math.Max(0f, (float)when - StartedAt);'; Failure='a time-limit finish reads exactly the limit at any start time' },
    @{ Name='score-finish-stamp-arithmetic'; Find='scoreReached ? (float)(when - StartedAt)'; Replace='scoreReached ? Math.Max(0f, (float)when - StartedAt)'; Failure='a score limit reached on the deadline reads the full limit' },
    @{ Name='finish-ignores-score-time'; Find='_finishedElapsed = scoreReached ? (float)(when - StartedAt) : TimeLimitSeconds;'; Replace='_finishedElapsed = TimeLimitSeconds;'; Failure='score result uses correct faction and actual finish time' },
    @{ Name='live-clock-uncapped'; Find='return TimeLimitSeconds > 0 ? Math.Min(played, TimeLimitSeconds) : played;'; Replace='return played;'; Failure='the live clock never reads above the time limit' },
    @{ Name='live-cap-without-limit'; Find='return TimeLimitSeconds > 0 ? Math.Min(played, TimeLimitSeconds) : played;'; Replace='return Math.Min(played, TimeLimitSeconds);'; Failure='a match without a time limit keeps an uncapped clock' },
    @{ Name='score-finish-needs-limit'; Find='_finishedElapsed = scoreReached ? (float)(when - StartedAt) : TimeLimitSeconds;'; Replace='_finishedElapsed = scoreReached && TimeLimitSeconds > 0 ? (float)(when - StartedAt) : TimeLimitSeconds;'; Failure='a score finish without a time limit keeps the time it was reached at' },
    @{ Name='live-clock-negative'; Find='float played = Math.Max(0f, now - StartedAt);'; Replace='float played = now - StartedAt;'; Failure='a backward or invalid clock sample reads no played time' },
    @{ Name='live-clock-invalid-time'; Find=': Phase == TdmMatchPhase.Live && ValidTime(now) ? LiveElapsed(now) : 0f;'; Replace=': Phase == TdmMatchPhase.Live ? LiveElapsed(now) : 0f;'; Failure='a backward or invalid clock sample reads no played time' }
)
foreach ($fault in $matchFaults) { $fault.Path = $matchSource; $fault.Property = 'MatchSource' }
$faults += $matchFaults
Test-ArenaSourceFaults -Project (Join-Path $PSScriptRoot 'DominationPolicyChecks.csproj') -Token 'DOMINATION_POLICY_CHECKS_PASSED' -Properties @() -Faults $faults
