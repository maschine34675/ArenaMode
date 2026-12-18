using System;
using System.Collections.Generic;

namespace ArenaMode.Modes;

/// <summary>
/// Objective-specific lifecycle. Physical eligibility belongs to the runtime;
/// this policy owns readiness, simulation-time accounting and a frozen result.
/// It deliberately does not reinterpret TDM kill totals as objective points.
/// The played time is kept as a duration and never rebuilt from two absolute
/// float stamps: it does not exceed a time limit and is exactly the limit once
/// the match finished on its clock (see Finish), as in TeamDeathmatchMatchPolicy.
/// </summary>
internal sealed class DominationMatchPolicy
{
    private readonly DominationPolicy _objectives;
    private double _countdownEndsAt, _lastAdvancedAt;
    private float _lastStartUpdate = -1f, _finishedElapsed;
    private bool _localUsec = true;

    internal DominationMatchPolicy(int scoreLimit = 300, int timeLimitSeconds = 600, int pointCount = 3)
    {
        if (scoreLimit < 0 || scoreLimit > 1000) throw new ArgumentOutOfRangeException(nameof(scoreLimit));
        if (timeLimitSeconds < 0 || timeLimitSeconds > 7200) throw new ArgumentOutOfRangeException(nameof(timeLimitSeconds));
        _objectives = new DominationPolicy(pointCount);
        ScoreLimit = scoreLimit;
        TimeLimitSeconds = timeLimitSeconds;
    }

    internal int ScoreLimit { get; }
    internal int TimeLimitSeconds { get; }
    internal TdmMatchPhase Phase { get; private set; }
    internal TdmMatchResult Result { get; private set; }
    internal string Reason { get; private set; }
    internal float StartedAt { get; private set; }
    internal IReadOnlyList<DominationPointState> Points => _objectives.Points;
    internal int UsecScore => _objectives.UsecScore;
    internal int BearScore => _objectives.BearScore;
    internal int FriendlyScore => _localUsec ? UsecScore : BearScore;
    internal int OpponentScore => _localUsec ? BearScore : UsecScore;

    internal void UpdateStart(float now, bool rosterReady)
    {
        if (!ValidTime(now) || now < _lastStartUpdate
            || Phase == TdmMatchPhase.Live || Phase == TdmMatchPhase.Finished) return;
        _lastStartUpdate = now;
        if (Phase == TdmMatchPhase.Assembling)
        {
            if (rosterReady)
            {
                Phase = TdmMatchPhase.Countdown;
                _countdownEndsAt = (double)now + TeamDeathmatchMatchPolicy.CountdownSeconds;
            }
            return;
        }
        if (!rosterReady) { Phase = TdmMatchPhase.Assembling; return; }
        if (now < _countdownEndsAt) return;
        // Slow release frames never charge the interval before combat starts.
        StartedAt = now;
        _lastAdvancedAt = now;
        Phase = TdmMatchPhase.Live;
    }

    internal void Advance(float now, IReadOnlyList<DominationOccupancy> occupancy, bool localUsec)
    {
        if (Phase != TdmMatchPhase.Live || !ValidTime(now) || now <= _lastAdvancedAt) return;
        double deadline = TimeLimitSeconds > 0 ? (double)StartedAt + TimeLimitSeconds : double.PositiveInfinity;
        double end = Math.Min(now, deadline);
        double duration = end - _lastAdvancedAt;
        if (duration <= 0d) return;
        if (duration > DominationPolicy.MaxStepSeconds)
        {
            // A long unsampled interval has no trustworthy occupancy history.
            // Discard it instead of inventing capture/income, then resume from
            // the new sample time. The real match deadline still applies.
            _lastAdvancedAt = end;
            _localUsec = localUsec;
            if (end >= deadline) Finish(end, false);
            return;
        }

        double applied;
        if (ScoreLimit > 0)
            applied = _objectives.AdvanceUntilScoreLimit(duration, occupancy, ScoreLimit);
        else
        {
            _objectives.Advance(duration, occupancy);
            applied = duration;
        }
        _localUsec = localUsec;
        _lastAdvancedAt += applied;
        bool scoreReached = ScoreLimit > 0 && Math.Max(UsecScore, BearScore) >= ScoreLimit;
        if (scoreReached || end >= deadline) Finish(_lastAdvancedAt, scoreReached);
    }

    private void Finish(double when, bool scoreReached)
    {
        Result = FriendlyScore > OpponentScore ? TdmMatchResult.Won
            : FriendlyScore < OpponentScore ? TdmMatchResult.Lost : TdmMatchResult.Draw;
        Reason = scoreReached ? "Score limit reached" : "Time limit reached";
        // The finish used to be stored as the float stamp (float)when and read back as FinishedAt - StartedAt. On the
        // deadline, when is StartedAt + TimeLimitSeconds; in float32 that sum rounds once it needs a larger exponent
        // than StartedAt, and the difference then read one unit in the last place beside the limit (599.99994 s for
        // 600 s, shown as 09:59 on the result panel), the defect issue 5 found in Team Deathmatch. Advance finishes
        // without the score limit only once its clipped clock reached the deadline (end never passes it), so that
        // finish is exactly the limit, which float32 holds exactly (whole seconds up to 7200). The limit is stated, not
        // computed: the difference of the double stamps reads the same there only because every step's sum happens
        // to be exact. A score finish keeps the time it was reached at: the difference of the two double stamps,
        // rounded once to float32. when lies at most a double rounding past the deadline, which that rounding cannot
        // carry above the limit.
        _finishedElapsed = scoreReached ? (float)(when - StartedAt) : TimeLimitSeconds;
        Phase = TdmMatchPhase.Finished;
    }

    internal float Elapsed(float now) => Phase == TdmMatchPhase.Finished ? _finishedElapsed
        : Phase == TdmMatchPhase.Live && ValidTime(now) ? LiveElapsed(now) : 0f;

    // The live clock reads the simulation clock directly, while Advance finishes the match only when the runtime's
    // next tick samples it: a reader earlier in the frame the deadline passed (a give-up completing, a HUD refresh, a
    // hitch) sees the clock past the limit, and the finish would then turn it back to the limit. The reading is capped
    // instead, like the remaining time on the HUD, so the clock never reads above the limit or runs backwards on a
    // time-limit finish. Math.Max takes float32 arguments: a runtime that keeps float intermediates wider (ECMA-335
    // allows it) narrows the difference where it passes it.
    private float LiveElapsed(float now)
    {
        float played = Math.Max(0f, now - StartedAt);
        return TimeLimitSeconds > 0 ? Math.Min(played, TimeLimitSeconds) : played;
    }

    internal int CountdownRemaining(float now) => Phase == TdmMatchPhase.Countdown && ValidTime(now)
        ? Math.Max(1, (int)Math.Ceiling(_countdownEndsAt - now)) : 0;

    private static bool ValidTime(float now) => !float.IsNaN(now) && !float.IsInfinity(now) && now >= 0f;
}
