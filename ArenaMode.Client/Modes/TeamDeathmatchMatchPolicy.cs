using System;

namespace ArenaMode.Modes;

internal enum TdmMatchPhase { Assembling, Countdown, Live, Finished }
internal enum TdmMatchResult { None, Won, Lost, Draw }

/// <summary>
/// One raid's immutable rules and terminal decision. Times use the simulation
/// clock: a paused raid does not consume countdown or match time. This policy
/// owns no actors, configuration, UI, or native stop/respawn operations.
/// </summary>
internal sealed class TeamDeathmatchMatchPolicy
{
    internal const float CountdownSeconds = 3f;
    internal const float ResultSeconds = 15f;
    internal int KillLimit { get; }
    internal int TimeLimitSeconds { get; }
    internal TdmMatchPhase Phase { get; private set; }
    internal TdmMatchResult Result { get; private set; }
    internal string Reason { get; private set; }
    internal int FriendlyKills { get; private set; }
    internal int OpponentKills { get; private set; }
    internal float StartedAt { get; private set; }
    internal float FinishedAt { get; private set; }
    private float _countdownEndsAt;

    internal TeamDeathmatchMatchPolicy(int killLimit, int timeLimitSeconds)
    {
        if (killLimit < 0 || killLimit > 1000) throw new ArgumentOutOfRangeException(nameof(killLimit));
        if (timeLimitSeconds < 0 || timeLimitSeconds > 7200) throw new ArgumentOutOfRangeException(nameof(timeLimitSeconds));
        KillLimit = killLimit;
        TimeLimitSeconds = timeLimitSeconds;
    }

    internal void Update(float now, bool rosterReady, int friendlyKills, int opponentKills)
    {
        if (float.IsNaN(now) || float.IsInfinity(now) || Phase == TdmMatchPhase.Finished) return;
        if (Phase == TdmMatchPhase.Assembling)
        {
            if (rosterReady)
            {
                Phase = TdmMatchPhase.Countdown;
                _countdownEndsAt = now + CountdownSeconds;
            }
            return;
        }
        if (Phase == TdmMatchPhase.Countdown)
        {
            if (!rosterReady) { Phase = TdmMatchPhase.Assembling; return; }
            if (now < _countdownEndsAt) return;
            // A slow frame must not charge match time before combat was released.
            StartedAt = now;
            Phase = TdmMatchPhase.Live;
            return;
        }

        bool timeReached = TimeLimitSeconds > 0 && now - StartedAt >= TimeLimitSeconds;
        bool killsReached = KillLimit > 0 && Math.Max(friendlyKills, opponentKills) >= KillLimit;
        if (!timeReached && !killsReached) return;
        FriendlyKills = friendlyKills;
        OpponentKills = opponentKills;
        Result = friendlyKills > opponentKills ? TdmMatchResult.Won
            : friendlyKills < opponentKills ? TdmMatchResult.Lost : TdmMatchResult.Draw;
        Reason = killsReached ? "Kill limit reached" : "Time limit reached";
        FinishedAt = timeReached ? StartedAt + TimeLimitSeconds : now;
        Phase = TdmMatchPhase.Finished;
    }

    internal float Elapsed(float now) => Phase == TdmMatchPhase.Live
        ? Math.Max(0f, now - StartedAt)
        : Phase == TdmMatchPhase.Finished ? Math.Max(0f, FinishedAt - StartedAt) : 0f;

    internal int CountdownRemaining(float now) => Phase == TdmMatchPhase.Countdown
        ? Math.Max(1, (int)Math.Ceiling(_countdownEndsAt - now)) : 0;
}

/// <summary>
/// When the match-start checks run and how the assembly timer reads (2026-11-29). Pure: the mode keeps its 1 Hz
/// duties (refill, retire, activation validation, relation reconcile, scoreboard sync) on its own tick; only the
/// ready check, the countdown end and the gate-opening poll may run between two of those ticks, every
/// <see cref="FastSeconds"/> of simulation time, and only after the last full tick completed cleanly.
/// </summary>
internal static class TeamDeathmatchStartCadence
{
    internal const float FastSeconds = 0.25f;

    /// <summary>
    /// A fast start check is due. <paramref name="lastFullTickClean"/> is true only when the previous 1 Hz tick ran
    /// every validation to its end (no early return, no failure) and nothing has marked a new one as urgent.
    /// Only the phases that wait on readiness or on the gates are fast: a live or finished match is never touched.
    /// </summary>
    internal static bool FastCheckDue(float now, float nextFastAt, bool lastFullTickClean, TdmMatchPhase? phase, bool announced)
        => lastFullTickClean && !announced && !float.IsNaN(now) && now >= nextFastAt
           && (phase == TdmMatchPhase.Assembling || phase == TdmMatchPhase.Countdown);

    internal static float NextFastAt(float now) => now + FastSeconds;

    /// <summary>Seconds since assembly began on the simulation clock; 0 before it began or on a bad clock.</summary>
    internal static float AssemblyElapsed(float now, float startedAt)
        => startedAt < 0f || float.IsNaN(now) || float.IsInfinity(now) || now < startedAt ? 0f : now - startedAt;

    /// <summary>"m:ss" (whole seconds, rounded down); minutes keep growing past an hour: 61:05.</summary>
    internal static string FormatElapsed(float seconds)
    {
        int total = float.IsNaN(seconds) || seconds < 0f ? 0 : (int)Math.Min(seconds, 359999f);
        return (total / 60).ToString(System.Globalization.CultureInfo.InvariantCulture) + ":"
            + (total % 60).ToString("00", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The HUD text while assembling: the old text first, so a reader of "ASSEMBLING TEAMS" still matches.</summary>
    internal static string AssemblingText(float now, float startedAt)
        => startedAt < 0f ? "ASSEMBLING TEAMS" : "ASSEMBLING TEAMS · " + FormatElapsed(AssemblyElapsed(now, startedAt));
}
