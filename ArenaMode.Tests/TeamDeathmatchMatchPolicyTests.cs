using System;
using System.Collections.Generic;
using ArenaMode.Modes;
using Xunit;

namespace ArenaMode.Tests;

/// <summary>
/// The Team Deathmatch match clock at its time limit (issue 5, 2026-12-17). The finish used to be stored as the
/// stamp <c>StartedAt + TimeLimitSeconds</c>; in float32 that sum rounds once it needs a larger exponent than the
/// start, the difference back then read one unit in the last place short of the limit, the reward capture
/// truncated that to one millisecond below the deadline and the server refused the whole match as unfinished.
/// These pin what the reward protocol and the HUD read from <see cref="TeamDeathmatchMatchPolicy"/>: a clock that
/// is exactly the limit after a finish on time, never above it while live, and never running backwards.
/// </summary>
public sealed class TeamDeathmatchMatchPolicyTests
{
    // ArenaRewardCapture.Milliseconds: the capture truncates, it does not round.
    private static long CaptureMilliseconds(float seconds) => Math.Max(0L, (long)(seconds * 1000d));

    // What the policy did before the fix, in explicit float32 steps.
    private static float StampArithmetic(float startedAt, int limit)
    {
        float finishedAt = (float)(startedAt + limit);
        return Math.Max(0f, (float)(finishedAt - startedAt));
    }

    private static TeamDeathmatchMatchPolicy Live(float startedAt, int kills, int seconds)
    {
        var policy = new TeamDeathmatchMatchPolicy(kills, seconds);
        policy.Update(startedAt - 10f, true, 0, 0);
        Assert.Equal(TdmMatchPhase.Countdown, policy.Phase);
        policy.Update(startedAt, true, 0, 0);
        Assert.Equal(TdmMatchPhase.Live, policy.Phase);
        Assert.Equal(startedAt, policy.StartedAt);
        return policy;
    }

    // The first frame time at which the policy's own test (played >= limit) holds.
    private static float FirstFrameAtTheLimit(float startedAt, int limit)
    {
        static bool Reached(float now, float startedAt, int limit) => Math.Max(0f, (float)(now - startedAt)) >= limit;
        float now = (float)(startedAt + limit);
        while (!Reached(now, startedAt, limit)) now = MathF.BitIncrement(now);
        while (Reached(MathF.BitDecrement(now), startedAt, limit)) now = MathF.BitDecrement(now);
        return now;
    }

    public static IEnumerable<object[]> ReportedStarts() =>
    [
        // The eight time-limit endings the reporter measured in the game: start of the live clock, limit, whether
        // the old arithmetic read short of the limit. Two were short. Two read 300.00006 s, above the limit and
        // therefore still 300,000 ms; the other four were exact.
        [491.508942f, 300, true],
        [1537.88831f, 600, true],
        [1023.11273f, 300, false],
        [892.467f, 300, false],
        [624.4923f, 300, false],
        [2677.23486f, 300, false],
        [3109.47632f, 900, false],
        [4173.51953f, 300, false],
        // The default limit of 600 s at a start the old arithmetic lost, and the longest allowed match.
        [512.213684f, 600, true],
        [1000.61371f, 7200, true],
    ];

    [Theory]
    [MemberData(nameof(ReportedStarts))]
    public void TheTestDataIsWhatTheOldStampArithmeticLostOrKept(float startedAt, int limit, bool shortBefore)
        => Assert.Equal(shortBefore, CaptureMilliseconds(StampArithmetic(startedAt, limit)) < limit * 1000L);

    [Theory]
    [MemberData(nameof(ReportedStarts))]
    public void AFinishOnTheTimeLimitReadsExactlyTheLimit(float startedAt, int limit, bool shortBefore)
    {
        _ = shortBefore;
        foreach (float overshoot in new[] { 0f, 0.016f, 0.5f, 30f })
        {
            var policy = Live(startedAt, 0, limit);
            policy.Update(FirstFrameAtTheLimit(startedAt, limit) + overshoot, false, 3, 2);

            Assert.Equal(TdmMatchPhase.Finished, policy.Phase);
            Assert.True(policy.TimedOut);
            Assert.Equal("Time limit reached", policy.Reason);
            Assert.Equal(TdmMatchResult.Won, policy.Result);
            Assert.Equal((float)limit, policy.Elapsed(startedAt + limit + 1000f));
            Assert.Equal(limit * 1000L, CaptureMilliseconds(policy.Elapsed(0f)));
            Assert.Equal(limit * 1000L, policy.RewardMinimumElapsedMilliseconds);
        }
    }

    [Fact]
    public void EveryStartTimeAndLimitFinishesOnTheFullLimit()
    {
        // A fixed pseudo-random walk over the first 2.5 hours of game time. The old arithmetic lost a share of
        // these (counted, so the sample provably contains the defect); the policy must lose none.
        uint state = 0x2545F491;
        int shortBefore = 0, cases = 0;
        foreach (int limit in new[] { 1, 60, 300, 600, 1200, 3600, 7200 })
        for (int i = 0; i < 4000; i++)
        {
            state = state * 1664525u + 1013904223u;
            float startedAt = 1f + (state >> 8) / (float)(1 << 24) * 9000f;
            if (CaptureMilliseconds(StampArithmetic(startedAt, limit)) < limit * 1000L) shortBefore++;
            var policy = Live(startedAt, 0, limit);
            policy.Update(FirstFrameAtTheLimit(startedAt, limit), false, 0, 0);
            Assert.True(policy.Phase == TdmMatchPhase.Finished && policy.TimedOut
                && policy.Elapsed(0f) == limit && CaptureMilliseconds(policy.Elapsed(0f)) == limit * 1000L,
                $"start {startedAt:R}, limit {limit}: elapsed {policy.Elapsed(0f):R}");
            cases++;
        }
        Assert.Equal(28000, cases);
        Assert.InRange(shortBefore, 2000, 2500);
    }

    [Theory]
    [MemberData(nameof(ReportedStarts))]
    public void TheLiveClockNeverReadsAboveTheLimitAndTheFinishNeverTurnsItBack(float startedAt, int limit, bool shortBefore)
    {
        _ = shortBefore;
        var policy = Live(startedAt, 0, limit);
        float atLimit = FirstFrameAtTheLimit(startedAt, limit);
        float previous = 0f;
        // Readings without an update in between: a kill callback reads the clock before the tick that finishes.
        float now = atLimit;
        for (int i = 0; i < 6; i++) now = MathF.BitDecrement(now);
        for (int i = 0; i < 12; i++, now = MathF.BitIncrement(now))
        {
            float reading = policy.Elapsed(now);
            Assert.True(reading >= previous && reading <= limit, $"reading {reading:R} after {previous:R}");
            previous = reading;
        }
        foreach (float late in new[] { atLimit + 0.016f, atLimit + 5f, atLimit + 100f })
        {
            Assert.Equal((float)limit, policy.Elapsed(late));
            Assert.Equal(TdmMatchPhase.Live, policy.Phase);
        }
        Assert.Equal(0L, policy.RewardMinimumElapsedMilliseconds);

        policy.Update(atLimit + 100f, false, 0, 0);
        Assert.Equal(TdmMatchPhase.Finished, policy.Phase);
        Assert.True(policy.Elapsed(0f) >= previous);
        Assert.Equal((float)limit, policy.Elapsed(0f));
    }

    [Fact]
    public void TheClockAndTheLimitDecisionNeverDisagree()
    {
        // Around the deadline, frame by frame: an update leaves the match live exactly as long as the clock it
        // then reports is below the limit. The policy takes both from one expression, so the first assertion
        // holds by construction today; it is here for the day the two are written apart again (a decision in
        // double, or without the clamp, lets them differ by one unit in the last place).
        foreach (var data in ReportedStarts())
        {
            float startedAt = (float)data[0];
            int limit = (int)data[1];
            float now = FirstFrameAtTheLimit(startedAt, limit);
            for (int i = 0; i < 4; i++) now = MathF.BitDecrement(now);
            for (int i = 0; i < 8; i++, now = MathF.BitIncrement(now))
            {
                var policy = Live(startedAt, 0, limit);
                float reading = policy.Elapsed(now);
                policy.Update(now, false, 0, 0);
                Assert.Equal(reading >= limit, policy.Phase == TdmMatchPhase.Finished);
                Assert.Equal(policy.Phase == TdmMatchPhase.Finished ? limit : reading, policy.Elapsed(now));
            }
        }
    }

    [Fact]
    public void AKillLimitFinishBeforeTheDeadlineKeepsItsOwnTimeAndAssertsNoTimeout()
    {
        var policy = Live(491.508942f, 5, 300);
        float now = 491.508942f + 100f;
        float live = policy.Elapsed(now);
        policy.Update(now, false, 5, 3);

        Assert.Equal(TdmMatchPhase.Finished, policy.Phase);
        Assert.False(policy.TimedOut);
        Assert.Equal("Kill limit reached", policy.Reason);
        Assert.Equal(live, policy.Elapsed(9000f));
        Assert.InRange(policy.Elapsed(9000f), 99.99f, 100.01f);
        Assert.Equal(0L, policy.RewardMinimumElapsedMilliseconds);
    }

    [Fact]
    public void AKillLimitReachedInTheUpdateTheClockExpiredStillReportsTheFullTime()
    {
        var policy = Live(491.508942f, 5, 300);
        policy.Update(491.508942f + 400f, false, 5, 0);

        Assert.Equal(TdmMatchPhase.Finished, policy.Phase);
        Assert.Equal("Kill limit reached", policy.Reason);
        Assert.True(policy.TimedOut);
        Assert.Equal(300f, policy.Elapsed(0f));
        Assert.Equal(300000L, policy.RewardMinimumElapsedMilliseconds);
    }

    [Fact]
    public void AMatchWithoutATimeLimitKeepsAnUncappedClockAndNeverTimesOut()
    {
        var policy = Live(100f, 25, 0);
        Assert.Equal(99900f, policy.Elapsed(100000f));
        policy.Update(100000f, false, 25, 24);

        Assert.Equal(TdmMatchPhase.Finished, policy.Phase);
        Assert.False(policy.TimedOut);
        Assert.Equal(99900f, policy.Elapsed(0f));
        Assert.Equal(0L, policy.RewardMinimumElapsedMilliseconds);
    }

    [Fact]
    public void NothingIsAssertedBeforeAFinish()
    {
        var policy = new TeamDeathmatchMatchPolicy(0, 300);
        Assert.Equal(0L, policy.RewardMinimumElapsedMilliseconds);
        policy.Update(100f, true, 0, 0);
        Assert.Equal(TdmMatchPhase.Countdown, policy.Phase);
        Assert.Equal(0f, policy.Elapsed(5000f));
        Assert.False(policy.TimedOut);
        Assert.Equal(0L, policy.RewardMinimumElapsedMilliseconds);
        policy.Update(103f, true, 0, 0);
        Assert.Equal(TdmMatchPhase.Live, policy.Phase);
        Assert.Equal(0L, policy.RewardMinimumElapsedMilliseconds);
        Assert.False(policy.TimedOut);
    }
}
