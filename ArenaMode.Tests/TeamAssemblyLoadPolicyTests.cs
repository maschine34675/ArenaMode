using ArenaMode.Performance;

namespace ArenaMode.Tests;

public sealed class TeamAssemblyLoadPolicyTests
{
    private const int Game = TeamAssemblyLoadPolicy.GameRaidLimit;
    private const int Max = TeamAssemblyLoadPolicy.MaxLimit;

    /// <summary>Stands in for the lock: applies what the policy asks to write.</summary>
    private static bool Step(ref TeamAssemblyLoadPolicy.State s, int wanted, ref int lockValue)
    {
        if (!TeamAssemblyLoadPolicy.Step(ref s, wanted, lockValue, out int write)) return false;
        lockValue = write;
        return true;
    }

    [Theory]
    [InlineData(false, 8, 0)]
    [InlineData(true, 0, 0)]
    [InlineData(true, 1, 0)]
    [InlineData(true, -5, 0)]
    [InlineData(true, 2, 2)]
    [InlineData(true, 64, 64)]
    [InlineData(true, Max, Max)]
    [InlineData(true, Max + 1, Max)]
    [InlineData(true, int.MaxValue, Max)]
    public void TheSettingAsksForALimitOnlyWhileAssemblingAndOnlyAboveTheGamesOwn(bool assembling, int configured, int wanted)
        => Assert.Equal(wanted, TeamAssemblyLoadPolicy.Wanted(assembling, configured));

    [Fact]
    public void TheCeilingCanNeverBeMistakenForTheGamesUnlimited()
        => Assert.True(Max > Game && Max < int.MaxValue);

    [Theory]
    [InlineData(false, 10f, 0f)]
    [InlineData(true, 0f, 0f)]
    [InlineData(true, -1f, 0f)]
    [InlineData(true, float.NaN, 0f)]
    [InlineData(true, 0.5f, 0.5f)]
    [InlineData(true, 10f, 10f)]
    [InlineData(true, 500f, TeamAssemblyLoadPolicy.MaxStepBudget)]
    public void TheStepBudgetIsAskedForOnlyWhileAssemblingAndOnlyAboveZero(bool assembling, float configured, float wanted)
        => Assert.Equal(wanted, TeamAssemblyLoadPolicy.WantedStepBudget(assembling, configured));

    [Fact]
    public void TheGamesRaidLimitIsLiftedOnceAndHandedBack()
    {
        var s = default(TeamAssemblyLoadPolicy.State);
        int lockValue = Game;

        Assert.True(Step(ref s, 8, ref lockValue));
        Assert.Equal(8, lockValue);
        Assert.True(s.Held);

        // Holding costs no further write.
        Assert.False(Step(ref s, 8, ref lockValue));
        Assert.False(Step(ref s, 8, ref lockValue));
        Assert.Equal(8, lockValue);

        Assert.True(Step(ref s, 0, ref lockValue));
        Assert.Equal(Game, lockValue);
        Assert.False(s.Held);

        // Nothing held: nothing to hand back.
        Assert.False(Step(ref s, 0, ref lockValue));
        Assert.Equal(Game, lockValue);
    }

    [Fact]
    public void WithTheSettingOffNothingIsEverWritten()
    {
        var s = default(TeamAssemblyLoadPolicy.State);
        foreach (int found in new[] { Game, int.MaxValue, 0, 7 })
        {
            int lockValue = found;
            Assert.False(Step(ref s, TeamAssemblyLoadPolicy.Wanted(true, 1), ref lockValue));
            Assert.False(Step(ref s, TeamAssemblyLoadPolicy.Wanted(false, 64), ref lockValue));
            Assert.Equal(found, lockValue);
            Assert.False(s.Held);
        }
    }

    [Theory]
    [InlineData(int.MaxValue)]
    [InlineData(4)]
    [InlineData(0)]
    public void ALimitThatIsNotTheGamesRaidValueIsNeverLifted(int found)
    {
        var s = default(TeamAssemblyLoadPolicy.State);
        int lockValue = found;

        Assert.False(Step(ref s, 8, ref lockValue));
        Assert.Equal(found, lockValue);
        Assert.False(s.Held);

        Assert.False(Step(ref s, 0, ref lockValue));
        Assert.Equal(found, lockValue);
    }

    [Fact]
    public void TheGamesResetOnLeavingTheRaidIsNotAnsweredWithAStaleOne()
    {
        var s = default(TeamAssemblyLoadPolicy.State);
        int lockValue = Game;
        Assert.True(Step(ref s, 8, ref lockValue));

        // The game leaves the raid under the hold.
        lockValue = int.MaxValue;

        Assert.False(Step(ref s, 0, ref lockValue));
        Assert.Equal(int.MaxValue, lockValue);
        Assert.False(s.Held);
    }

    [Fact]
    public void AHoldSomebodyElseOverwroteIsForgottenWhileStillWanted()
    {
        var s = default(TeamAssemblyLoadPolicy.State);
        int lockValue = Game;
        Assert.True(Step(ref s, 8, ref lockValue));

        lockValue = 3;
        Assert.False(Step(ref s, 8, ref lockValue));
        Assert.Equal(3, lockValue);
        Assert.False(s.Held);

        // And it does not come back as a write later.
        Assert.False(Step(ref s, 0, ref lockValue));
        Assert.Equal(3, lockValue);
    }

    [Fact]
    public void TheNextRaidsLimitIsLiftedAgainAfterAHoldWasLost()
    {
        var s = default(TeamAssemblyLoadPolicy.State);
        int lockValue = Game;
        Assert.True(Step(ref s, 8, ref lockValue));
        lockValue = int.MaxValue;
        Assert.False(Step(ref s, 0, ref lockValue));

        // The game starts the next raid.
        lockValue = Game;
        Assert.True(Step(ref s, 4, ref lockValue));
        Assert.Equal(4, lockValue);
        Assert.True(Step(ref s, 0, ref lockValue));
        Assert.Equal(Game, lockValue);
    }

    [Fact]
    public void AChangedSettingIsFollowedUnderTheHoldAndTheGamesValueIsWhatGoesBack()
    {
        var s = default(TeamAssemblyLoadPolicy.State);
        int lockValue = Game;
        Assert.True(Step(ref s, 2, ref lockValue));
        Assert.True(Step(ref s, 16, ref lockValue));
        Assert.Equal(16, lockValue);
        Assert.False(Step(ref s, 16, ref lockValue));

        Assert.True(Step(ref s, 0, ref lockValue));
        Assert.Equal(Game, lockValue);
    }

    [Fact]
    public void TheGameWritingItsRaidValueUnderAHoldEndsTheHoldAndTheNextStepLiftsAgain()
    {
        var s = default(TeamAssemblyLoadPolicy.State);
        int lockValue = Game;
        Assert.True(Step(ref s, 8, ref lockValue));

        lockValue = Game;
        Assert.True(Step(ref s, 8, ref lockValue));
        Assert.Equal(8, lockValue);
        Assert.True(s.Held);
    }

    [Fact]
    public void AWindowAddsUpWhatEachFrameShowed()
    {
        var w = default(TeamAssemblyLoadPolicy.Window);
        w.Sample(0.010f, loading: false, lockRead: true, inFlight: 0, limit: 1);   // idle
        w.Sample(0.020f, loading: true, lockRead: true, inFlight: 1, limit: 1);    // one bundle, at the limit
        w.Sample(0.030f, loading: true, lockRead: true, inFlight: 0, limit: 1);    // pool build: nothing in flight
        w.Sample(0.040f, loading: true, lockRead: true, inFlight: 5, limit: 8);    // lifted, below the limit
        w.Sample(0.100f, loading: true, lockRead: true, inFlight: 8, limit: 8);    // lifted, at the limit

        Assert.Equal(5, w.Frames);
        Assert.Equal(0.200f, w.Seconds, 4);
        Assert.Equal(0.100f, w.MaxFrameSeconds, 4);
        Assert.Equal(0.190f, w.LoadingSeconds, 4);
        Assert.Equal(0.160f, w.BundleSeconds, 4);
        Assert.Equal(0.120f, w.AtLimitSeconds, 4);
        Assert.Equal(8, w.PeakInFlight);
        Assert.Equal(1, w.LowestLimit);
        Assert.Equal(8, w.HighestLimit);
        Assert.True(w.LockSeen);
    }

    [Fact]
    public void AnUnreadableLockCountsFramesButNoBundles()
    {
        var w = default(TeamAssemblyLoadPolicy.Window);
        w.Sample(0.050f, loading: true, lockRead: false, inFlight: 0, limit: 0);
        w.Sample(float.NaN, loading: true, lockRead: false, inFlight: 0, limit: 0);
        w.Sample(-1f, loading: false, lockRead: false, inFlight: 0, limit: 0);

        Assert.Equal(3, w.Frames);
        Assert.Equal(0.050f, w.Seconds, 4);
        Assert.Equal(0.050f, w.LoadingSeconds, 4);
        Assert.Equal(0f, w.BundleSeconds);
        Assert.Equal(0f, w.AtLimitSeconds);
        Assert.False(w.LockSeen);
        Assert.Contains("bundle limit not readable", TeamAssemblyLoadPolicy.Summary(w, "assembly ended", 8, 0f, "Game", -1));
    }

    [Fact]
    public void TheSummaryReadsAsOneLineWithInvariantNumbers()
    {
        var w = default(TeamAssemblyLoadPolicy.Window);
        for (int i = 0; i < 3; i++) w.Sample(0.5f, loading: true, lockRead: true, inFlight: 8, limit: 8);
        w.Sample(0.5f, loading: false, lockRead: true, inFlight: 0, limit: 8);

        string line = TeamAssemblyLoadPolicy.Summary(w, "assembly ended", 8, 12.5f, "High", 0);

        Assert.Equal(
            "Team assembly loading: window 2.0s (assembly ended), 4 frames, mean frame 500.0 ms, max frame 500 ms; "
            + "bundle limit 8 (setting 8, step budget setting 12.5, async priority High); "
            + "a bot load in flight 75% of the time, bundles loading 75%, at the limit 75%; "
            + "peak 8 bundles at once, 0 in flight at the end.", line);
    }

    [Fact]
    public void TheSummaryNamesALimitThatChangedDuringTheWindowAndTheGamesUnlimited()
    {
        var w = default(TeamAssemblyLoadPolicy.Window);
        w.Sample(0.1f, loading: true, lockRead: true, inFlight: 1, limit: 1);
        w.Sample(0.1f, loading: true, lockRead: true, inFlight: 3, limit: int.MaxValue);

        string line = TeamAssemblyLoadPolicy.Summary(w, "session reset", 1, 0f, "Game", 3);

        Assert.Contains("window 0.2s (session reset)", line);
        Assert.Contains("bundle limit 1 to unlimited (setting 1, step budget setting 0, async priority Game)", line);
        Assert.Contains("peak 3 bundles at once, 3 in flight at the end.", line);
    }

    [Fact]
    public void AnEmptyWindowDoesNotDivideByZero()
    {
        string line = TeamAssemblyLoadPolicy.Summary(default, "assembly ended", 1, 0f, "Game", 0);
        Assert.Contains("window 0.0s (assembly ended), 0 frames, mean frame 0.0 ms", line);
        Assert.Contains("a bot load in flight 0% of the time", line);
    }
}
