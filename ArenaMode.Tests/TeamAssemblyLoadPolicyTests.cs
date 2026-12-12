using System.Text.RegularExpressions;
using System.Globalization;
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
    [InlineData(true, 8, 8)]
    [InlineData(true, Max, Max)]
    [InlineData(true, 32, Max)]
    [InlineData(true, 64, Max)]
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
        w.Sample(0.010f, loading: false, lockRead: true, inFlight: 0, limit: 1, appliedBudget: 0f);   // idle
        w.Sample(0.020f, loading: true, lockRead: true, inFlight: 1, limit: 1, appliedBudget: 0f);    // one bundle, at the limit
        w.Sample(0.030f, loading: true, lockRead: true, inFlight: 0, limit: 1, appliedBudget: 0f);    // pool build: nothing in flight
        w.Sample(0.040f, loading: true, lockRead: true, inFlight: 5, limit: 8, appliedBudget: 0f);    // lifted, below the limit
        w.Sample(0.100f, loading: true, lockRead: true, inFlight: 8, limit: 8, appliedBudget: 0f);    // lifted, at the limit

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
        w.Sample(0.050f, loading: true, lockRead: false, inFlight: 0, limit: 0, appliedBudget: 0f);
        w.Sample(float.NaN, loading: true, lockRead: false, inFlight: 0, limit: 0, appliedBudget: 0f);
        w.Sample(-1f, loading: false, lockRead: false, inFlight: 0, limit: 0, appliedBudget: 0f);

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
        for (int i = 0; i < 3; i++) w.Sample(0.5f, loading: true, lockRead: true, inFlight: 8, limit: 8, appliedBudget: 12.5f);
        w.Sample(0.5f, loading: false, lockRead: true, inFlight: 0, limit: 8, appliedBudget: 0f);

        string line = TeamAssemblyLoadPolicy.Summary(w, "assembly ended", 8, 12.5f, "High", 0);

        Assert.Equal(
            "Team assembly loading: window 2.0s (assembly ended), 4 frames, mean frame 500.0 ms, max frame 500 ms; "
            + "bundle limit 8 (setting 8, step budget setting 12.5, async priority High); "
            + "load boost 75% of the time at step budget 12.5; "
            + "a bot load in flight 75% of the time, bundles loading 75%, at the limit 75%; "
            + "peak 8 bundles at once, 0 in flight at the end.", line);
    }

    [Fact]
    public void TheSummaryNamesALimitThatChangedDuringTheWindowAndTheGamesUnlimited()
    {
        var w = default(TeamAssemblyLoadPolicy.Window);
        w.Sample(0.1f, loading: true, lockRead: true, inFlight: 1, limit: 1, appliedBudget: 0f);
        w.Sample(0.1f, loading: true, lockRead: true, inFlight: 3, limit: int.MaxValue, appliedBudget: 0f);

        string line = TeamAssemblyLoadPolicy.Summary(w, "session reset", 1, 0f, "Game", 3);

        Assert.Contains("window 0.2s (session reset)", line);
        Assert.Contains("bundle limit 1 to unlimited (setting 1, step budget setting 0, async priority Game)", line);
        Assert.Contains("load boost never held; ", line);
        Assert.Contains("peak 3 bundles at once, 3 in flight at the end.", line);
    }

    [Fact]
    public void AnEmptyWindowDoesNotDivideByZero()
    {
        string line = TeamAssemblyLoadPolicy.Summary(default, "assembly ended", 1, 0f, "Game", 0);
        Assert.Contains("window 0.0s (assembly ended), 0 frames, mean frame 0.0 ms", line);
        Assert.Contains("a bot load in flight 0% of the time", line);
    }

    [Fact]
    public void ALockThatBecomesReadableLaterStartsItsLimitRangeThere()
    {
        var w = default(TeamAssemblyLoadPolicy.Window);
        w.Sample(0.1f, loading: true, lockRead: false, inFlight: 0, limit: 0, appliedBudget: 0f);
        w.Sample(0.1f, loading: true, lockRead: true, inFlight: 2, limit: 8, appliedBudget: 0f);

        Assert.True(w.LockSeen);
        Assert.Equal(8, w.LowestLimit);
        Assert.Equal(8, w.HighestLimit);
        Assert.Contains("bundle limit 8 (setting", TeamAssemblyLoadPolicy.Summary(w, "assembly ended", 8, 0f, "Game", 0));
    }

    [Fact]
    public void AOneFrameWindowKnowsItsLimit()
    {
        var w = default(TeamAssemblyLoadPolicy.Window);
        w.Sample(0.25f, loading: true, lockRead: true, inFlight: 1, limit: 4, appliedBudget: 0f);

        Assert.Equal(4, w.LowestLimit);
        Assert.Equal(4, w.HighestLimit);
        Assert.Equal(1, w.PeakInFlight);
        Assert.Equal(0.25f, w.BundleSeconds, 4);
        Assert.Equal(0f, w.AtLimitSeconds);
    }

    [Fact]
    public void ThePeakIsTakenFromFramesBelowTheLimitToo()
    {
        var w = default(TeamAssemblyLoadPolicy.Window);
        w.Sample(0.1f, loading: true, lockRead: true, inFlight: 4, limit: 4, appliedBudget: 0f);    // at the limit
        w.Sample(0.1f, loading: true, lockRead: true, inFlight: 9, limit: 16, appliedBudget: 0f);   // below it, the peak
        w.Sample(0.1f, loading: true, lockRead: true, inFlight: 20, limit: 16, appliedBudget: 0f);  // above a lowered limit

        Assert.Equal(20, w.PeakInFlight);
        Assert.Equal(0.2f, w.AtLimitSeconds, 4);
    }

    [Fact]
    public void SharesAreByTimeNotByFrames()
    {
        var w = default(TeamAssemblyLoadPolicy.Window);
        w.Sample(0.9f, loading: true, lockRead: true, inFlight: 1, limit: 1, appliedBudget: 3f);
        for (int i = 0; i < 9; i++) w.Sample(0.0111112f, loading: false, lockRead: true, inFlight: 0, limit: 1, appliedBudget: 0f);

        string line = TeamAssemblyLoadPolicy.Summary(w, "assembly ended", 1, 0f, "Game", 0);

        Assert.Contains("window 1.0s (assembly ended), 10 frames, mean frame 100.0 ms, max frame 900 ms", line);
        Assert.Contains("load boost 90% of the time at step budget 3; ", line);
        Assert.Contains("a bot load in flight 90% of the time, bundles loading 90%, at the limit 90%", line);
    }

    [Fact]
    public void TheBoostPartNamesABudgetThatChangedAndIgnoresFramesWithoutAHold()
    {
        var w = default(TeamAssemblyLoadPolicy.Window);
        w.Sample(0.1f, loading: true, lockRead: true, inFlight: 0, limit: 1, appliedBudget: 0f);
        w.Sample(0.1f, loading: true, lockRead: true, inFlight: 0, limit: 1, appliedBudget: 10f);
        w.Sample(0.1f, loading: true, lockRead: true, inFlight: 0, limit: 1, appliedBudget: 1f);
        w.Sample(0.1f, loading: true, lockRead: true, inFlight: 0, limit: 1, appliedBudget: float.NaN);

        Assert.Equal(0.2f, w.BoostSeconds, 4);
        Assert.Equal(1f, w.LowestBudget);
        Assert.Equal(10f, w.HighestBudget);
        Assert.Contains("load boost 50% of the time at step budget 1 to 10; ",
            TeamAssemblyLoadPolicy.Summary(w, "assembly ended", 1, 10f, "Game", 0));
    }

    /// <summary>
    /// What ships: the bundle limit lifted to 8 while the teams assemble and never outside the window, and the
    /// step budget off, so <see cref="TeamAssemblyLoadPolicy.WantedStepBudget"/> asks for nothing. The limit is an
    /// ordinary Performance setting, the step budget a developer measurement in Diagnostics. Read from the source,
    /// because the settings class binds against BepInEx and is not part of this project.
    /// </summary>
    [Fact]
    public void TheBundleLimitShipsLiftedToEightAndTheStepBudgetOff()
    {
        string settings = File.ReadAllText(Path.Combine(RepoFiles.Root, "ArenaMode.Client", "Config", "Settings.cs"));

        // Default and range of each bind; the range is the first one after the bind's name, which is its own.
        var limits = Regex.Matches(settings,
            @"config\.Bind\(""Performance"",\s*""TeamAssemblyBundleLoads"",\s*([^,]+),.*?new AcceptableValueRange<int>\((\d+),\s*(\d+)\)",
            RegexOptions.Singleline);
        var budgets = Regex.Matches(settings,
            @"config\.Bind\(""Diagnostics"",\s*""TeamAssemblyStepBudget"",\s*([^,]+),.*?new AcceptableValueRange<float>\(([\d.]+)f,\s*([\d.]+)f\)",
            RegexOptions.Singleline);
        Assert.True(limits.Count == 1, "the bundle limit setting is bound exactly once in Performance, with a range");
        Assert.True(budgets.Count == 1, "the step budget setting is bound exactly once in Diagnostics, with a range");
        var limit = limits[0];
        var budget = budgets[0];

        // The ranges end where the policy clamps, so no value a user can set is cut silently.
        Assert.Equal(TeamAssemblyLoadPolicy.GameRaidLimit, int.Parse(limit.Groups[2].Value, CultureInfo.InvariantCulture));
        Assert.Equal(TeamAssemblyLoadPolicy.MaxLimit, int.Parse(limit.Groups[3].Value, CultureInfo.InvariantCulture));
        Assert.Equal(16, TeamAssemblyLoadPolicy.MaxLimit); // the owner's range of 2026-12-12: 1 to 16, was 1 to 256
        Assert.Equal(0f, float.Parse(budget.Groups[2].Value, CultureInfo.InvariantCulture));
        Assert.Equal(TeamAssemblyLoadPolicy.MaxStepBudget, float.Parse(budget.Groups[3].Value, CultureInfo.InvariantCulture));

        int shippedLimit = int.Parse(limit.Groups[1].Value.Trim(), CultureInfo.InvariantCulture);
        float shippedBudget = float.Parse(budget.Groups[1].Value.Trim().TrimEnd('f'), CultureInfo.InvariantCulture);
        Assert.Equal(8, shippedLimit);
        Assert.Equal(8, TeamAssemblyLoadPolicy.Wanted(true, shippedLimit));
        Assert.Equal(0, TeamAssemblyLoadPolicy.Wanted(false, shippedLimit));
        Assert.Equal(0f, TeamAssemblyLoadPolicy.WantedStepBudget(true, shippedBudget));
    }
}
