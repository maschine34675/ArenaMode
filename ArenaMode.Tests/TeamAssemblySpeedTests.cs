using ArenaMode.Bots;
using ArenaMode.Modes;
using Xunit;

namespace ArenaMode.Tests;

/// <summary>
/// The pure halves of the 2026-11-29 assembly work: the 0.25 s start-check cadence and the assembly timer text
/// (<see cref="TeamDeathmatchStartCadence"/>), and the preparation probe's lines and sums
/// (<see cref="TeamPreparationProbePolicy"/>).
/// </summary>
public sealed class TeamAssemblySpeedTests
{
    [Theory]
    [InlineData(10.00f, 10.25f, false)]
    [InlineData(10.24f, 10.25f, false)]
    [InlineData(10.25f, 10.25f, true)]
    [InlineData(11.00f, 10.25f, true)]
    public void AFastCheckIsDueOnlyOnceTheQuarterSecondHasPassed(float now, float nextFastAt, bool due)
        => Assert.Equal(due, TeamDeathmatchStartCadence.FastCheckDue(now, nextFastAt, true, TdmMatchPhase.Assembling, false));

    [Fact]
    public void TheQuarterSecondIsTheOnlyCadenceAndItAdvancesFromNow()
    {
        Assert.Equal(0.25f, TeamDeathmatchStartCadence.FastSeconds);
        Assert.Equal(12.25f, TeamDeathmatchStartCadence.NextFastAt(12f));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, true)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    public void OnlyTheWaitingPhasesAreChecked(int phase, bool due)
        => Assert.Equal(due, TeamDeathmatchStartCadence.FastCheckDue(5f, 1f, true, (TdmMatchPhase)phase, false));

    [Fact]
    public void NoPhaseAtAllIsNeverDue()
        => Assert.False(TeamDeathmatchStartCadence.FastCheckDue(5f, 1f, true, null, false));

    [Fact]
    public void AFullTickThatDidNotFinishItsValidationsHoldsTheFastChecksBack()
        => Assert.False(TeamDeathmatchStartCadence.FastCheckDue(5f, 1f, false, TdmMatchPhase.Assembling, false));

    [Fact]
    public void AnAnnouncedMatchIsNeverChecked()
        => Assert.False(TeamDeathmatchStartCadence.FastCheckDue(5f, 1f, true, TdmMatchPhase.Countdown, true));

    [Fact]
    public void ABadClockIsNeverDue()
        => Assert.False(TeamDeathmatchStartCadence.FastCheckDue(float.NaN, 1f, true, TdmMatchPhase.Assembling, false));

    [Theory]
    [InlineData(0f, "0:00")]
    [InlineData(0.99f, "0:00")]
    [InlineData(23.4f, "0:23")]
    [InlineData(59.99f, "0:59")]
    [InlineData(60f, "1:00")]
    [InlineData(65f, "1:05")]
    [InlineData(600f, "10:00")]
    [InlineData(3665f, "61:05")]
    [InlineData(-3f, "0:00")]
    [InlineData(float.NaN, "0:00")]
    public void ElapsedTimeReadsAsMinutesAndWholeSeconds(float seconds, string text)
        => Assert.Equal(text, TeamDeathmatchStartCadence.FormatElapsed(seconds));

    [Fact]
    public void ElapsedTimeCountsFromTheStartAndNeverGoesNegative()
    {
        Assert.Equal(23f, TeamDeathmatchStartCadence.AssemblyElapsed(123f, 100f));
        Assert.Equal(0f, TeamDeathmatchStartCadence.AssemblyElapsed(99f, 100f));
        Assert.Equal(0f, TeamDeathmatchStartCadence.AssemblyElapsed(50f, -1f));
        Assert.Equal(0f, TeamDeathmatchStartCadence.AssemblyElapsed(float.PositiveInfinity, 100f));
    }

    [Fact]
    public void TheAssemblingTextKeepsTheOldTextAsItsPrefix()
    {
        Assert.Equal("ASSEMBLING TEAMS", TeamDeathmatchStartCadence.AssemblingText(5f, -1f));
        Assert.Equal("ASSEMBLING TEAMS · 0:23", TeamDeathmatchStartCadence.AssemblingText(123f, 100f));
        Assert.StartsWith("ASSEMBLING TEAMS", TeamDeathmatchStartCadence.AssemblingText(1000f, 3f));
    }

    private static TeamPreparationSample Miss(float create, float backend, float bundle, int frames, float maxMs = -1f, bool boost = false)
        => new()
        {
            CreateSeconds = create, BackendSeconds = backend, BundleSeconds = bundle, PrefabKeys = 36,
            Frames = frames, MaxFrameMs = maxMs, BoostActive = boost,
        };

    [Fact]
    public void AMissLineNamesTheBackendTheBundlesAndTheFrames()
    {
        string line = TeamPreparationProbePolicy.DescribeCreate(3, "USEC", Miss(12.5f, 11f, 1f, 750, 61.5f, true));
        Assert.Equal("Team Deathmatch preparation probe: request 3 (USEC): create=12.500s = backend 11.000s (LoadBots round trip) "
            + "+ bundles 1.000s (36 prefab keys) + other 0.500s; frames=750, mean frame 16.7 ms, max frame 61.5 ms; "
            + "load boost active during it.", line);
    }

    [Fact]
    public void APoolHitSaysThereWasNoBackendCall()
    {
        var sample = new TeamPreparationSample
        {
            CreateSeconds = 0.8f, PoolHit = true, BundleSeconds = 0.7f, PrefabKeys = 20, Frames = 40,
        };
        string line = TeamPreparationProbePolicy.DescribeCreate(7, "BEAR", sample);
        Assert.Contains("backend 0.000s (pool hit, no backend call)", line);
        Assert.Contains("bundles 0.700s (20 prefab keys)", line);
        Assert.Contains("other 0.100s", line);
        Assert.Contains("load boost not active during it.", line);
        Assert.DoesNotContain("max frame", line);
    }

    [Fact]
    public void AnUnseenPhaseIsReportedAsUnknownNotAsZero()
    {
        var sample = new TeamPreparationSample { CreateSeconds = 2f, Frames = 0, PrefabKeys = -1 };
        string line = TeamPreparationProbePolicy.DescribeCreate(1, "USEC", sample);
        Assert.Contains("backend n/a", line);
        Assert.Contains("bundles n/a", line);
        Assert.Contains("frames=0;", line);
        Assert.DoesNotContain("mean frame", line);
    }

    [Fact]
    public void TheOtherPartIsTheRemainderAndNeverNegative()
    {
        Assert.Equal(0.25f, TeamPreparationProbePolicy.OtherSeconds(Miss(2f, 1f, 0.75f, 10)), 3);
        Assert.Equal(0f, TeamPreparationProbePolicy.OtherSeconds(Miss(1f, 1f, 0.5f, 10)));
    }

    [Fact]
    public void TheMeanFrameIsTheElapsedTimeOverTheFrames()
    {
        Assert.Equal(20f, TeamPreparationProbePolicy.MeanFrameMs(2f, 100)!.Value, 3);
        Assert.Null(TeamPreparationProbePolicy.MeanFrameMs(2f, 0));
    }

    [Fact]
    public void TheSummaryAddsUpSumsAndMaxima()
    {
        var stats = new TeamPreparationFactionStats();
        stats.Add(Miss(14f, 12f, 1.5f, 800));
        stats.Add(Miss(4f, 3f, 0.5f, 240));
        stats.Add(new TeamPreparationSample { CreateSeconds = 0.75f, PoolHit = true, BundleSeconds = 0.5f, Frames = 40 });
        Assert.Equal(3, stats.Requests);
        Assert.Equal(1, stats.PoolHits);
        Assert.Equal(18.75, stats.CreateSum, 3);
        Assert.Equal(14.0, stats.CreateMax, 3);
        Assert.Equal(15.0, stats.BackendSum, 3);
        Assert.Equal(2.5, stats.BundleSum, 3);
        Assert.Equal("Team Deathmatch assembly summary USEC: 3 requests, create sum 18.750s max 14.000s, backend sum 15.000s "
            + "(1 pool hits), bundles sum 2.500s.", TeamPreparationProbePolicy.DescribeSummary("USEC", stats));
    }

    [Fact]
    public void ARequestWithoutHookAttributionIsCountedAndSaidSo()
    {
        var stats = new TeamPreparationFactionStats();
        stats.Add(new TeamPreparationSample { CreateSeconds = 3f, Frames = 10 });
        Assert.Equal(1, stats.Unattributed);
        Assert.EndsWith(", 1 without hook attribution.", TeamPreparationProbePolicy.DescribeSummary("BEAR", stats));
    }

    [Fact]
    public void AnEmptyFactionHasAShortSummary()
        => Assert.Equal("Team Deathmatch assembly summary BEAR: no preparation requests.",
            TeamPreparationProbePolicy.DescribeSummary("BEAR", new TeamPreparationFactionStats()));

    // The probe's hook targets, pinned on the source (the Harmony hooks cannot run offline). BotCreationData.Create is
    // called with spawner._botCreator, a BotCreatorClient, so it never reaches FillCreationDataWithProfiles/AddProfiles;
    // the real path is BotCreatorClient.GenerateProfile -> BotProfileClient.CreateProfile.
    private static string ProbeSource()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
                return File.ReadAllText(Path.Combine(dir.FullName, "ArenaMode.Client", "Bots", "TeamPreparationProbe.cs"))
                    .Replace("\r\n", "\n");
        throw new FileNotFoundException("repository root not found");
    }

    private static bool BindsTheRealPath(string source)
    {
        string code = string.Join("\n", source.Split('\n').Where(line => !line.TrimStart().StartsWith("///")));
        return code.Contains("nameof(BotProfileClient.CreateProfile)")
            && code.Contains("typeof(ABotProfileCreator), nameof(ABotProfileCreator.GetNewProfile)")
            && code.Contains("typeof(BotCreationData), nameof(BotCreationData.ChooseProfile)")
            && code.Contains("ICollection<ResourceKey> __2")
            && !code.Contains("FillCreationDataWithProfiles")
            && !code.Contains("AddProfiles");
    }

    [Fact]
    public void TheProbeBindsCreateProfileGetNewProfileAndChooseProfile()
        => Assert.True(BindsTheRealPath(ProbeSource()));

    [Fact]
    public void ARetargetToFillCreationDataWithProfilesIsRejected()
    {
        string source = ProbeSource();
        Assert.False(BindsTheRealPath(source.Replace("nameof(BotProfileClient.CreateProfile)",
            "nameof(BotProfileClient.FillCreationDataWithProfiles)")));
        Assert.False(BindsTheRealPath(source.Replace("nameof(BotCreationData.ChooseProfile)", "nameof(BotCreationData.AddProfiles)")));
    }
}
