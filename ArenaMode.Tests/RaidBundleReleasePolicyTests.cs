using ArenaMode.Performance;
using System.Globalization;
using Xunit;

namespace ArenaMode.Tests;

/// <summary>
/// The one decision of the automatic raid bundle release (docs/reviews/RAID-BUNDLE-RELEASE-20261130.md): may the holds of
/// the oldest finished Arena raid be given back now. Pure; the readings, the measured needs and the clock are the caller's.
/// A raid takes more at its peak than it leaves behind, so the decision is "free now minus what a raid takes" against a floor.
/// </summary>
public sealed class RaidBundleReleasePolicyTests
{
    private const long GB = 1024L * 1024L * 1024L;
    private const RaidBundleReleaseMode Tight = RaidBundleReleaseMode.WhenMemoryIsTight;

    // The defaults: RAM needs 2 GB at the peak and 2 GB must stay free, commit needs 6 GB and 0.5 GB must stay free,
    // video memory needs 4 GB and 2 GB must stay free.
    private const long RamKeeps = 4 * GB, CommitKeeps = 6 * GB + GB / 2, VideoKeeps = 6 * GB;

    // Plenty everywhere.
    private static RaidBundleMemory Plenty => new(40 * GB, 40 * GB, 40 * GB);

    private static RaidBundleNeed Unmeasured => RaidBundleNeed.Unmeasured;

    private static RaidBundleReleaseReason Decide(RaidBundleReleaseMode mode, RaidBundleMemory free, RaidBundleNeed need,
        float ramGB = 2f, float videoGB = 2f)
        => RaidBundleReleasePolicy.Decide(mode, free, need, ramGB, videoGB);

    private static RaidBundleReleaseReason Tightly(RaidBundleMemory free, RaidBundleNeed? need = null, float ramGB = 2f, float videoGB = 2f)
        => Decide(Tight, free, need ?? Unmeasured, ramGB, videoGB);

    [Fact]
    public void TheDefaultsAndLimitsHaveTheirContract()
    {
        Assert.Equal(0.5f, RaidBundleReleasePolicy.MinFreeGB);
        Assert.Equal(32f, RaidBundleReleasePolicy.MaxFreeGB);
        Assert.Equal(2f, RaidBundleReleasePolicy.DefaultFreeRamGB);
        Assert.Equal(2f, RaidBundleReleasePolicy.DefaultFreeVideoGB);
        Assert.Equal(2 * GB, RaidBundleReleasePolicy.DefaultRamNeedBytes);
        Assert.Equal(6 * GB, RaidBundleReleasePolicy.DefaultCommitNeedBytes);
        Assert.Equal(4 * GB, RaidBundleReleasePolicy.DefaultVideoNeedBytes);
        Assert.Equal(GB / 2, RaidBundleReleasePolicy.CommitFloorBytes);
        Assert.Equal(536_870_912L, RaidBundleReleasePolicy.CommitFloorBytes);
        Assert.Equal(0, (int)RaidBundleReleaseMode.WhenMemoryIsTight); // the default of a file that names no mode
        Assert.Equal(1, (int)RaidBundleReleaseMode.AfterEveryMatch);
        Assert.Equal(2, (int)RaidBundleReleaseMode.Off);
        Assert.Equal(0, (int)RaidBundleReleaseReason.Keep);
        Assert.Equal(1, (int)RaidBundleReleaseReason.AfterEveryMatch);
        Assert.Equal(2, (int)RaidBundleReleaseReason.LowFreeRam);
        Assert.Equal(3, (int)RaidBundleReleaseReason.LowFreeVideoMemory);
        Assert.Equal(4, (int)RaidBundleReleaseReason.MemoryUnknown);
        Assert.Equal(5, (int)RaidBundleReleaseReason.LowFreeCommit);
    }

    // ---- The modes -----------------------------------------------------------------------------------------------

    private static readonly (long Ram, long Commit, long Video)[] Readings =
    {
        (40 * GB, 40 * GB, 40 * GB), (-1, -1, -1), (0, 0, 0), (1, -1, -1), (-1, 1, 1),
    };

    private static readonly RaidBundleNeed[] Needs =
    {
        new(-1, -1, -1), new(0, 0, 0), new(50 * GB, 50 * GB, 50 * GB),
    };

    [Fact]
    public void AfterEveryMatchAlwaysReleasesWhateverTheMemoryIs()
    {
        foreach (var r in Readings)
        foreach (var need in Needs)
            Assert.Equal(RaidBundleReleaseReason.AfterEveryMatch,
                Decide(RaidBundleReleaseMode.AfterEveryMatch, new RaidBundleMemory(r.Ram, r.Commit, r.Video), need));
    }

    [Fact]
    public void OffNeverReleasesWhateverTheMemoryIs()
    {
        foreach (var r in Readings)
        foreach (var need in Needs)
            Assert.Equal(RaidBundleReleaseReason.Keep, Decide(RaidBundleReleaseMode.Off, new RaidBundleMemory(r.Ram, r.Commit, r.Video), need));
    }

    [Fact]
    public void AnUnknownModeValueKeepsEvenWhenMemoryIsTightOrUnknown()
    {
        foreach (var r in Readings)
        foreach (var need in Needs)
        foreach (var mode in new[] { (RaidBundleReleaseMode)99, (RaidBundleReleaseMode)(-1), (RaidBundleReleaseMode)3 })
            Assert.Equal(RaidBundleReleaseReason.Keep, Decide(mode, new RaidBundleMemory(r.Ram, r.Commit, r.Video), need));
    }

    [Fact]
    public void PlentyOfMemoryKeepsWithEveryNeed()
    {
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(Plenty));
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(Plenty, new RaidBundleNeed(0, 0, 0)));
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(Plenty, new RaidBundleNeed(30 * GB, 30 * GB, 30 * GB)));
    }

    // ---- Unknown readings -----------------------------------------------------------------------------------------

    [Fact]
    public void NothingKnownReleasesWithTheUnknownReasonWhateverTheNeed()
    {
        Assert.Equal(RaidBundleReleaseReason.MemoryUnknown, Tightly(RaidBundleMemory.Unknown));
        Assert.Equal(RaidBundleReleaseReason.MemoryUnknown, Tightly(RaidBundleMemory.Unknown, new RaidBundleNeed(0, 0, 0)));
        Assert.Equal(RaidBundleReleaseReason.MemoryUnknown, Tightly(new RaidBundleMemory(-1, -1, -1), new RaidBundleNeed(9 * GB, 9 * GB, 9 * GB)));
        Assert.Equal(RaidBundleReleaseReason.MemoryUnknown, Tightly(new RaidBundleMemory(-5, -2, -3)));
    }

    [Fact]
    public void AnUnknownValueDoesNotDecideAndTheKnownOnesStillDo()
    {
        // RAM unknown.
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(-1, 40 * GB, 40 * GB)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeCommit, Tightly(new RaidBundleMemory(-1, GB, 40 * GB)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeVideoMemory, Tightly(new RaidBundleMemory(-1, 40 * GB, GB)));
        // Commit unknown.
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(40 * GB, -1, 40 * GB)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(new RaidBundleMemory(GB, -1, 40 * GB)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeVideoMemory, Tightly(new RaidBundleMemory(40 * GB, -1, GB)));
        // Video memory unknown.
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(40 * GB, 40 * GB, -1)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(new RaidBundleMemory(GB, 40 * GB, -1)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeCommit, Tightly(new RaidBundleMemory(40 * GB, GB, -1)));
        // One value alone.
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(40 * GB, -1, -1)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(new RaidBundleMemory(0, -1, -1)));
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(-1, 40 * GB, -1)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeCommit, Tightly(new RaidBundleMemory(-1, 0, -1)));
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(-1, -1, 40 * GB)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeVideoMemory, Tightly(new RaidBundleMemory(-1, -1, 0)));
    }

    [Fact]
    public void ZeroFreeIsKnownAndLowForEveryValue()
    {
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(new RaidBundleMemory(0, 40 * GB, 40 * GB), new RaidBundleNeed(0, 0, 0)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeCommit, Tightly(new RaidBundleMemory(40 * GB, 0, 40 * GB), new RaidBundleNeed(0, 0, 0)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeVideoMemory, Tightly(new RaidBundleMemory(40 * GB, 40 * GB, 0), new RaidBundleNeed(0, 0, 0)));
    }

    // ---- The defaults, each value alone, exact boundaries ----------------------------------------------------------

    [Fact]
    public void RamAloneDecidesAtTheDefaultNeedPlusFloorAndOneByteUnderReleases()
    {
        Assert.Equal(4_294_967_296L, RamKeeps); // 2 GB floor and 2 GB assumed need
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(RamKeeps, 40 * GB, 40 * GB)));
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(RamKeeps + 1, 40 * GB, 40 * GB)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(new RaidBundleMemory(RamKeeps - 1, 40 * GB, 40 * GB)));
    }

    [Fact]
    public void CommitAloneDecidesAtTheDefaultNeedPlusTheFixedFloorAndOneByteUnderReleases()
    {
        Assert.Equal(6_979_321_856L, CommitKeeps); // 6 GB assumed need and 0.5 GB floor
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(40 * GB, CommitKeeps, 40 * GB)));
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(40 * GB, CommitKeeps + 1, 40 * GB)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeCommit, Tightly(new RaidBundleMemory(40 * GB, CommitKeeps - 1, 40 * GB)));
    }

    [Fact]
    public void VideoAloneDecidesAtTheDefaultNeedPlusFloorAndOneByteUnderReleases()
    {
        Assert.Equal(6_442_450_944L, VideoKeeps); // 4 GB assumed need and 2 GB floor
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(40 * GB, 40 * GB, VideoKeeps)));
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(40 * GB, 40 * GB, VideoKeeps + 1)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeVideoMemory, Tightly(new RaidBundleMemory(40 * GB, 40 * GB, VideoKeeps - 1)));
    }

    [Fact]
    public void ThreeValuesAtTheirBoundaryAllKeepAndAnyOneByteUnderReleases()
    {
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(RamKeeps, CommitKeeps, VideoKeeps)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(new RaidBundleMemory(RamKeeps - 1, CommitKeeps, VideoKeeps)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeCommit, Tightly(new RaidBundleMemory(RamKeeps, CommitKeeps - 1, VideoKeeps)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeVideoMemory, Tightly(new RaidBundleMemory(RamKeeps, CommitKeeps, VideoKeeps - 1)));
    }

    // ---- The order RAM, commit, video -------------------------------------------------------------------------------

    [Fact]
    public void TheReasonIsNamedInTheOrderRamCommitVideo()
    {
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(new RaidBundleMemory(0, 0, 0)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(new RaidBundleMemory(0, 0, 40 * GB)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(new RaidBundleMemory(0, 40 * GB, 0)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(new RaidBundleMemory(0, 40 * GB, 40 * GB)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeCommit, Tightly(new RaidBundleMemory(40 * GB, 0, 0)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeCommit, Tightly(new RaidBundleMemory(40 * GB, 0, 40 * GB)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeVideoMemory, Tightly(new RaidBundleMemory(40 * GB, 40 * GB, 0)));
    }

    [Fact]
    public void TheOrderHoldsWithMeasuredNeedsToo()
    {
        var need = new RaidBundleNeed(10 * GB, 10 * GB, 10 * GB);
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(new RaidBundleMemory(11 * GB, 11 * GB, 11 * GB), need));
        Assert.Equal(RaidBundleReleaseReason.LowFreeCommit, Tightly(new RaidBundleMemory(13 * GB, 10 * GB, 10 * GB), need));
        Assert.Equal(RaidBundleReleaseReason.LowFreeVideoMemory, Tightly(new RaidBundleMemory(13 * GB, 13 * GB, 10 * GB), need));
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(13 * GB, 12 * GB, 13 * GB), need));
    }

    // ---- A measured need against the assumed one ---------------------------------------------------------------------

    [Fact]
    public void AMeasuredRamNeedReplacesTheDefaultInBothDirections()
    {
        // 3 GB free: the default (2 GB) would release, a measured 1 GB need keeps (3 - 1 = 2 = floor), 1 GB + 1 releases.
        var free = new RaidBundleMemory(3 * GB, 40 * GB, 40 * GB);
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(free));
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(free, new RaidBundleNeed(GB, -1, -1)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(free, new RaidBundleNeed(GB + 1, -1, -1)));
        // 5 GB free: the default keeps, a measured 3 GB need releases at exactly one byte over.
        free = new RaidBundleMemory(5 * GB, 40 * GB, 40 * GB);
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(free));
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(free, new RaidBundleNeed(3 * GB, -1, -1)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(free, new RaidBundleNeed(3 * GB + 1, -1, -1)));
    }

    [Fact]
    public void AMeasuredCommitNeedReplacesTheDefaultInBothDirections()
    {
        var free = new RaidBundleMemory(40 * GB, 3 * GB, 40 * GB);
        Assert.Equal(RaidBundleReleaseReason.LowFreeCommit, Tightly(free));
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(free, new RaidBundleNeed(-1, 2 * GB + GB / 2, -1)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeCommit, Tightly(free, new RaidBundleNeed(-1, 2 * GB + GB / 2 + 1, -1)));
        free = new RaidBundleMemory(40 * GB, 9 * GB, 40 * GB);
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(free));
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(free, new RaidBundleNeed(-1, 8 * GB + GB / 2, -1)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeCommit, Tightly(free, new RaidBundleNeed(-1, 8 * GB + GB / 2 + 1, -1)));
    }

    [Fact]
    public void AMeasuredVideoNeedReplacesTheDefaultInBothDirections()
    {
        var free = new RaidBundleMemory(40 * GB, 40 * GB, 3 * GB);
        Assert.Equal(RaidBundleReleaseReason.LowFreeVideoMemory, Tightly(free));
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(free, new RaidBundleNeed(-1, -1, GB)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeVideoMemory, Tightly(free, new RaidBundleNeed(-1, -1, GB + 1)));
        free = new RaidBundleMemory(40 * GB, 40 * GB, 6 * GB);
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(free));
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(free, new RaidBundleNeed(-1, -1, 4 * GB)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeVideoMemory, Tightly(free, new RaidBundleNeed(-1, -1, 4 * GB + 1)));
    }

    [Fact]
    public void AMeasuredNeedOfZeroIsMeasuredAndNotTheDefault()
    {
        // With the default need these would release; a measured need of nothing leaves the floor alone to decide.
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(2 * GB, 40 * GB, 40 * GB), new RaidBundleNeed(0, -1, -1)));
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(40 * GB, GB / 2, 40 * GB), new RaidBundleNeed(-1, 0, -1)));
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(40 * GB, 40 * GB, 2 * GB), new RaidBundleNeed(-1, -1, 0)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(new RaidBundleMemory(2 * GB - 1, 40 * GB, 40 * GB), new RaidBundleNeed(0, -1, -1)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeCommit, Tightly(new RaidBundleMemory(40 * GB, GB / 2 - 1, 40 * GB), new RaidBundleNeed(-1, 0, -1)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeVideoMemory, Tightly(new RaidBundleMemory(40 * GB, 40 * GB, 2 * GB - 1), new RaidBundleNeed(-1, -1, 0)));
    }

    [Fact]
    public void ANegativeNeedIsUnmeasuredWhateverItsValue()
    {
        var free = new RaidBundleMemory(3 * GB, 3 * GB, 3 * GB);
        Assert.Equal(Tightly(free), Tightly(free, new RaidBundleNeed(-7, -7, -7)));
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(free, new RaidBundleNeed(-7, -7, -7)));
    }

    [Fact]
    public void AMixedNeedMeasuresOneValueAndAssumesTheOthers()
    {
        // RAM measured at 0, commit and video unmeasured: the assumed 6 GB and 4 GB still count.
        var need = new RaidBundleNeed(0, -1, -1);
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(2 * GB, CommitKeeps, VideoKeeps), need));
        Assert.Equal(RaidBundleReleaseReason.LowFreeCommit, Tightly(new RaidBundleMemory(2 * GB, CommitKeeps - 1, VideoKeeps), need));
        Assert.Equal(RaidBundleReleaseReason.LowFreeVideoMemory, Tightly(new RaidBundleMemory(2 * GB, CommitKeeps, VideoKeeps - 1), need));
        // Commit measured at 0, RAM and video unmeasured.
        need = new RaidBundleNeed(-1, 0, -1);
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(RamKeeps, GB / 2, VideoKeeps), need));
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(new RaidBundleMemory(RamKeeps - 1, GB / 2, VideoKeeps), need));
        Assert.Equal(RaidBundleReleaseReason.LowFreeVideoMemory, Tightly(new RaidBundleMemory(RamKeeps, GB / 2, VideoKeeps - 1), need));
        // Video measured at 0, RAM and commit unmeasured.
        need = new RaidBundleNeed(-1, -1, 0);
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(RamKeeps, CommitKeeps, 2 * GB), need));
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(new RaidBundleMemory(RamKeeps - 1, CommitKeeps, 2 * GB), need));
        Assert.Equal(RaidBundleReleaseReason.LowFreeCommit, Tightly(new RaidBundleMemory(RamKeeps, CommitKeeps - 1, 2 * GB), need));
    }

    [Fact]
    public void ANeedOnAnUnknownValueDecidesNothing()
    {
        var need = new RaidBundleNeed(50 * GB, 50 * GB, 50 * GB);
        Assert.Equal(RaidBundleReleaseReason.LowFreeCommit, Tightly(new RaidBundleMemory(-1, 40 * GB, -1), need));
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(new RaidBundleMemory(40 * GB, -1, -1), need));
        Assert.Equal(RaidBundleReleaseReason.LowFreeVideoMemory, Tightly(new RaidBundleMemory(-1, -1, 40 * GB), need));
    }

    // ---- The two settings: clamped, NaN is the default, the commit floor is fixed ---------------------------------------

    [Theory]
    [InlineData(0.5f, GB / 2)]
    [InlineData(0.1f, GB / 2)]
    [InlineData(0f, GB / 2)]
    [InlineData(-3f, GB / 2)]
    [InlineData(float.NegativeInfinity, GB / 2)]
    [InlineData(1f, GB)]
    [InlineData(2f, 2 * GB)]
    [InlineData(32f, 32 * GB)]
    [InlineData(33f, 32 * GB)]
    [InlineData(1000f, 32 * GB)]
    [InlineData(float.PositiveInfinity, 32 * GB)]
    public void TheFloorIsClampedToItsRange(float setting, long expectedBytes)
    {
        Assert.Equal(expectedBytes, RaidBundleReleasePolicy.Floor(setting, 7f));
    }

    [Fact]
    public void ANaNFloorIsTheCallersDefault()
    {
        Assert.Equal(2 * GB, RaidBundleReleasePolicy.Floor(float.NaN, 2f));
        Assert.Equal(GB + GB / 2, RaidBundleReleasePolicy.Floor(float.NaN, 1.5f));
        Assert.Equal(32 * GB, RaidBundleReleasePolicy.Floor(float.NaN, 100f)); // the default is clamped as well
    }

    [Theory]
    [InlineData(0.1f, GB / 2)]
    [InlineData(0f, GB / 2)]
    [InlineData(-1f, GB / 2)]
    [InlineData(float.NaN, 2 * GB)]
    [InlineData(2f, 2 * GB)]
    [InlineData(8f, 8 * GB)]
    [InlineData(100f, 32 * GB)]
    [InlineData(float.PositiveInfinity, 32 * GB)]
    public void TheRamSettingDecidesWithItsClampedValue(float setting, long floorBytes)
    {
        var need = new RaidBundleNeed(0, -1, -1); // measured: only the floor decides
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(floorBytes, 100 * GB, 100 * GB), need, ramGB: setting));
        Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(new RaidBundleMemory(floorBytes - 1, 100 * GB, 100 * GB), need, ramGB: setting));
    }

    [Theory]
    [InlineData(0.1f, GB / 2)]
    [InlineData(0f, GB / 2)]
    [InlineData(-1f, GB / 2)]
    [InlineData(float.NaN, 2 * GB)]
    [InlineData(1.5f, GB + GB / 2)]
    [InlineData(2f, 2 * GB)]
    [InlineData(8f, 8 * GB)]
    [InlineData(100f, 32 * GB)]
    [InlineData(float.PositiveInfinity, 32 * GB)]
    public void TheVideoSettingDecidesWithItsClampedValue(float setting, long floorBytes)
    {
        var need = new RaidBundleNeed(-1, -1, 0);
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(100 * GB, 100 * GB, floorBytes), need, videoGB: setting));
        Assert.Equal(RaidBundleReleaseReason.LowFreeVideoMemory, Tightly(new RaidBundleMemory(100 * GB, 100 * GB, floorBytes - 1), need, videoGB: setting));
    }

    [Fact]
    public void TheRamSettingDoesNotMoveTheVideoFloorAndTheOtherWayRound()
    {
        var need = new RaidBundleNeed(0, 0, 0);
        // RAM floor 8 GB, video floor 2 GB: 8 GB free RAM keeps, 2 GB free video memory keeps.
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(8 * GB, GB, 2 * GB), need, ramGB: 8f, videoGB: 2f));
        // RAM floor 2 GB, video floor 8 GB: 2 GB free RAM keeps, 2 GB free video memory releases.
        Assert.Equal(RaidBundleReleaseReason.LowFreeVideoMemory, Tightly(new RaidBundleMemory(2 * GB, GB, 2 * GB), need, ramGB: 2f, videoGB: 8f));
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(2 * GB, GB, 8 * GB), need, ramGB: 2f, videoGB: 8f));
    }

    [Theory]
    [InlineData(0.5f, 0.5f)]
    [InlineData(32f, 32f)]
    [InlineData(float.NaN, float.NaN)]
    [InlineData(-1f, 100f)]
    public void TheCommitFloorIsFixedWhateverTheSettingsAre(float ramGB, float videoGB)
    {
        var need = new RaidBundleNeed(-1, 0, -1);
        Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(100 * GB, GB / 2, 100 * GB), need, ramGB, videoGB));
        Assert.Equal(RaidBundleReleaseReason.LowFreeCommit, Tightly(new RaidBundleMemory(100 * GB, GB / 2 - 1, 100 * GB), need, ramGB, videoGB));
    }

    // ---- Measure --------------------------------------------------------------------------------------------------------

    [Fact]
    public void MeasureIsWhatTheLowestReadingFellBelowTheLevelBefore()
    {
        var need = RaidBundleReleasePolicy.Measure(new RaidBundleMemory(10 * GB, 12 * GB, 8 * GB), new RaidBundleMemory(4 * GB, 5 * GB, 2 * GB));
        Assert.Equal(6 * GB, need.RamBytes);
        Assert.Equal(7 * GB, need.CommitBytes);
        Assert.Equal(6 * GB, need.VideoBytes);
    }

    [Fact]
    public void MeasureIsNeverNegativeAndEachValueStandsAlone()
    {
        var need = RaidBundleReleasePolicy.Measure(new RaidBundleMemory(4 * GB, 12 * GB, 8 * GB), new RaidBundleMemory(10 * GB, 5 * GB, 9 * GB));
        Assert.Equal(0, need.RamBytes);
        Assert.Equal(7 * GB, need.CommitBytes);
        Assert.Equal(0, need.VideoBytes);
        need = RaidBundleReleasePolicy.Measure(new RaidBundleMemory(10 * GB, 4 * GB, 8 * GB), new RaidBundleMemory(4 * GB, 5 * GB, 9 * GB));
        Assert.Equal(6 * GB, need.RamBytes);
        Assert.Equal(0, need.CommitBytes);
        Assert.Equal(0, need.VideoBytes);
        need = RaidBundleReleasePolicy.Measure(new RaidBundleMemory(1, 1, 1), new RaidBundleMemory(0, 0, 0));
        Assert.Equal(1, need.RamBytes);
        Assert.Equal(1, need.CommitBytes);
        Assert.Equal(1, need.VideoBytes);
    }

    [Fact]
    public void MeasureOfEqualReadingsIsAMeasuredZero()
    {
        var need = RaidBundleReleasePolicy.Measure(new RaidBundleMemory(5 * GB, 6 * GB, 7 * GB), new RaidBundleMemory(5 * GB, 6 * GB, 7 * GB));
        Assert.Equal(0, need.RamBytes);
        Assert.Equal(0, need.CommitBytes);
        Assert.Equal(0, need.VideoBytes);
    }

    [Fact]
    public void MeasureIsUnmeasuredWhereEitherReadingIsUnknown()
    {
        var known = new RaidBundleMemory(10 * GB, 10 * GB, 10 * GB);
        var need = RaidBundleReleasePolicy.Measure(RaidBundleMemory.Unknown, known);
        Assert.Equal(-1, need.RamBytes);
        Assert.Equal(-1, need.CommitBytes);
        Assert.Equal(-1, need.VideoBytes);
        need = RaidBundleReleasePolicy.Measure(known, RaidBundleMemory.Unknown);
        Assert.Equal(-1, need.RamBytes);
        Assert.Equal(-1, need.CommitBytes);
        Assert.Equal(-1, need.VideoBytes);
        need = RaidBundleReleasePolicy.Measure(new RaidBundleMemory(-1, 10 * GB, 10 * GB), new RaidBundleMemory(4 * GB, 4 * GB, -1));
        Assert.Equal(-1, need.RamBytes);
        Assert.Equal(6 * GB, need.CommitBytes);
        Assert.Equal(-1, need.VideoBytes);
        need = RaidBundleReleasePolicy.Measure(new RaidBundleMemory(10 * GB, -1, 10 * GB), new RaidBundleMemory(-1, 4 * GB, 4 * GB));
        Assert.Equal(-1, need.RamBytes);
        Assert.Equal(-1, need.CommitBytes);
        Assert.Equal(6 * GB, need.VideoBytes);
    }

    // ---- Lowest, Largest and the structs --------------------------------------------------------------------------------

    [Fact]
    public void LowestIsTheLowerValueByValue()
    {
        var lowest = RaidBundleMemory.Lowest(new RaidBundleMemory(5 * GB, 9 * GB, 3 * GB), new RaidBundleMemory(7 * GB, 2 * GB, 3 * GB));
        Assert.Equal(5 * GB, lowest.FreeRamBytes);
        Assert.Equal(2 * GB, lowest.FreeCommitBytes);
        Assert.Equal(3 * GB, lowest.FreeVideoBytes);
        lowest = RaidBundleMemory.Lowest(new RaidBundleMemory(7 * GB, 2 * GB, 1), new RaidBundleMemory(5 * GB, 9 * GB, 0));
        Assert.Equal(5 * GB, lowest.FreeRamBytes);
        Assert.Equal(2 * GB, lowest.FreeCommitBytes);
        Assert.Equal(0, lowest.FreeVideoBytes); // zero is a reading, and the lowest one
    }

    [Fact]
    public void AnUnknownValueNeverWinsInLowest()
    {
        var known = new RaidBundleMemory(5 * GB, 6 * GB, 7 * GB);
        var lowest = RaidBundleMemory.Lowest(RaidBundleMemory.Unknown, known);
        Assert.Equal((5 * GB, 6 * GB, 7 * GB), (lowest.FreeRamBytes, lowest.FreeCommitBytes, lowest.FreeVideoBytes));
        lowest = RaidBundleMemory.Lowest(known, RaidBundleMemory.Unknown);
        Assert.Equal((5 * GB, 6 * GB, 7 * GB), (lowest.FreeRamBytes, lowest.FreeCommitBytes, lowest.FreeVideoBytes));
        lowest = RaidBundleMemory.Lowest(new RaidBundleMemory(-1, 6 * GB, 0), new RaidBundleMemory(5 * GB, -1, -1));
        Assert.Equal((5 * GB, 6 * GB, 0L), (lowest.FreeRamBytes, lowest.FreeCommitBytes, lowest.FreeVideoBytes));
        lowest = RaidBundleMemory.Lowest(RaidBundleMemory.Unknown, RaidBundleMemory.Unknown);
        Assert.Equal((-1L, -1L, -1L), (lowest.FreeRamBytes, lowest.FreeCommitBytes, lowest.FreeVideoBytes));
        Assert.False(lowest.AnyKnown);
    }

    [Fact]
    public void LargestIsTheLargerValueByValue()
    {
        var largest = RaidBundleNeed.Largest(new RaidBundleNeed(5 * GB, 9 * GB, 3 * GB), new RaidBundleNeed(7 * GB, 2 * GB, 3 * GB));
        Assert.Equal((7 * GB, 9 * GB, 3 * GB), (largest.RamBytes, largest.CommitBytes, largest.VideoBytes));
        largest = RaidBundleNeed.Largest(new RaidBundleNeed(0, 0, 1), new RaidBundleNeed(0, 1, 0));
        Assert.Equal((0L, 1L, 1L), (largest.RamBytes, largest.CommitBytes, largest.VideoBytes));
    }

    [Fact]
    public void AnUnmeasuredValueNeverWinsInLargest()
    {
        var known = new RaidBundleNeed(5 * GB, 0, 7 * GB);
        var largest = RaidBundleNeed.Largest(RaidBundleNeed.Unmeasured, known);
        Assert.Equal((5 * GB, 0L, 7 * GB), (largest.RamBytes, largest.CommitBytes, largest.VideoBytes));
        largest = RaidBundleNeed.Largest(known, RaidBundleNeed.Unmeasured);
        Assert.Equal((5 * GB, 0L, 7 * GB), (largest.RamBytes, largest.CommitBytes, largest.VideoBytes));
        largest = RaidBundleNeed.Largest(new RaidBundleNeed(-1, 3, -1), new RaidBundleNeed(2, -1, -1));
        Assert.Equal((2L, 3L, -1L), (largest.RamBytes, largest.CommitBytes, largest.VideoBytes));
        largest = RaidBundleNeed.Largest(RaidBundleNeed.Unmeasured, RaidBundleNeed.Unmeasured);
        Assert.Equal((-1L, -1L, -1L), (largest.RamBytes, largest.CommitBytes, largest.VideoBytes));
    }

    [Fact]
    public void UnknownAndUnmeasuredAreMinusOneAndAnyKnownValueCounts()
    {
        var unknown = RaidBundleMemory.Unknown;
        Assert.Equal((-1L, -1L, -1L), (unknown.FreeRamBytes, unknown.FreeCommitBytes, unknown.FreeVideoBytes));
        Assert.False(unknown.AnyKnown);
        Assert.True(new RaidBundleMemory(0, -1, -1).AnyKnown);
        Assert.True(new RaidBundleMemory(-1, 0, -1).AnyKnown);
        Assert.True(new RaidBundleMemory(-1, -1, 0).AnyKnown);
        Assert.False(new RaidBundleMemory(-5, -2, -9).AnyKnown);
        var unmeasured = RaidBundleNeed.Unmeasured;
        Assert.Equal((-1L, -1L, -1L), (unmeasured.RamBytes, unmeasured.CommitBytes, unmeasured.VideoBytes));
    }

    // ---- The texts ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void DescribeNamesTheReadingTheNeedAndTheFloorInInvariantCulture()
    {
        var free = new RaidBundleMemory((long)(10.5 * GB), 8 * GB, 3 * GB);
        var need = new RaidBundleNeed((long)(1.5 * GB), 6 * GB, 2 * GB);
        const string expected = "RAM 10.5 GB free, a raid takes 1.5, 4.0 wanted at its peak; "
            + "commit 8.0 GB free, a raid takes 6.0, 0.5 wanted at its peak; "
            + "video memory 3.0 GB free, a raid takes 2.0, 2.5 wanted at its peak";
        var saved = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE");
            Assert.Equal(expected, RaidBundleReleasePolicy.Describe(free, need, 4f, 2.5f));
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            Assert.Equal(expected, RaidBundleReleasePolicy.Describe(free, need, 4f, 2.5f));
        }
        finally
        {
            CultureInfo.CurrentCulture = saved;
        }
    }

    [Fact]
    public void DescribeMarksAnUnmeasuredNeedAsAssumedPerValue()
    {
        var free = new RaidBundleMemory(20 * GB, 20 * GB, 12 * GB);
        Assert.Equal("RAM 20.0 GB free, a raid takes 2.0 (assumed), 2.0 wanted at its peak; "
            + "commit 20.0 GB free, a raid takes 6.0 (assumed), 0.5 wanted at its peak; "
            + "video memory 12.0 GB free, a raid takes 4.0 (assumed), 1.5 wanted at its peak",
            RaidBundleReleasePolicy.Describe(free, RaidBundleNeed.Unmeasured, 2f, 1.5f));
        Assert.Equal("RAM 20.0 GB free, a raid takes 0.0, 2.0 wanted at its peak; "
            + "commit 20.0 GB free, a raid takes 6.0 (assumed), 0.5 wanted at its peak; "
            + "video memory 12.0 GB free, a raid takes 4.0 (assumed), 1.5 wanted at its peak",
            RaidBundleReleasePolicy.Describe(free, new RaidBundleNeed(0, -1, -1), 2f, 1.5f));
        Assert.Equal("RAM 20.0 GB free, a raid takes 2.0 (assumed), 2.0 wanted at its peak; "
            + "commit 20.0 GB free, a raid takes 3.5, 0.5 wanted at its peak; "
            + "video memory 12.0 GB free, a raid takes 4.0 (assumed), 1.5 wanted at its peak",
            RaidBundleReleasePolicy.Describe(free, new RaidBundleNeed(-1, 3 * GB + GB / 2, -1), 2f, 1.5f));
        Assert.Equal("RAM 20.0 GB free, a raid takes 2.0 (assumed), 2.0 wanted at its peak; "
            + "commit 20.0 GB free, a raid takes 6.0 (assumed), 0.5 wanted at its peak; "
            + "video memory 12.0 GB free, a raid takes 3.0, 1.5 wanted at its peak",
            RaidBundleReleasePolicy.Describe(free, new RaidBundleNeed(-1, -1, 3 * GB), 2f, 1.5f));
    }

    [Fact]
    public void DescribeShowsTheClampedFloorsAndSaysWhatIsUnknown()
    {
        var free = new RaidBundleMemory(2 * GB, GB, 8 * GB);
        var need = new RaidBundleNeed(0, 0, 0);
        Assert.Equal("RAM 2.0 GB free, a raid takes 0.0, 32.0 wanted at its peak; "
            + "commit 1.0 GB free, a raid takes 0.0, 0.5 wanted at its peak; "
            + "video memory 8.0 GB free, a raid takes 0.0, 32.0 wanted at its peak",
            RaidBundleReleasePolicy.Describe(free, need, 100f, 500f));
        Assert.Equal("RAM 2.0 GB free, a raid takes 0.0, 0.5 wanted at its peak; "
            + "commit 1.0 GB free, a raid takes 0.0, 0.5 wanted at its peak; "
            + "video memory 8.0 GB free, a raid takes 0.0, 0.5 wanted at its peak",
            RaidBundleReleasePolicy.Describe(free, need, 0f, -4f));
        Assert.Equal("RAM 2.0 GB free, a raid takes 0.0, 2.0 wanted at its peak; "
            + "commit 1.0 GB free, a raid takes 0.0, 0.5 wanted at its peak; "
            + "video memory 8.0 GB free, a raid takes 0.0, 2.0 wanted at its peak",
            RaidBundleReleasePolicy.Describe(free, need, float.NaN, float.NaN));
        Assert.Equal("RAM not a limit or unknown; commit not a limit or unknown; video memory not a limit or unknown",
            RaidBundleReleasePolicy.Describe(RaidBundleMemory.Unknown, RaidBundleNeed.Unmeasured, 2f, 1.5f));
        Assert.Equal("RAM 2.0 GB free, a raid takes 2.0 (assumed), 2.0 wanted at its peak; commit not a limit or unknown; video memory not a limit or unknown",
            RaidBundleReleasePolicy.Describe(new RaidBundleMemory(2 * GB, -1, -1), RaidBundleNeed.Unmeasured, 2f, 1.5f));
        Assert.Equal("RAM not a limit or unknown; commit 1.0 GB free, a raid takes 6.0 (assumed), 0.5 wanted at its peak; video memory not a limit or unknown",
            RaidBundleReleasePolicy.Describe(new RaidBundleMemory(-1, GB, -1), RaidBundleNeed.Unmeasured, 2f, 1.5f));
        Assert.Equal("RAM not a limit or unknown; commit not a limit or unknown; video memory 1.0 GB free, a raid takes 4.0 (assumed), 1.5 wanted at its peak",
            RaidBundleReleasePolicy.Describe(new RaidBundleMemory(-1, -1, GB), RaidBundleNeed.Unmeasured, 2f, 1.5f));
    }

    [Fact]
    public void TheReasonTextsAreFixed()
    {
        Assert.Equal("after every match", RaidBundleReleasePolicy.Describe(RaidBundleReleaseReason.AfterEveryMatch));
        Assert.Equal("the next raid would leave too little RAM free", RaidBundleReleasePolicy.Describe(RaidBundleReleaseReason.LowFreeRam));
        Assert.Equal("the next raid would run the page file out", RaidBundleReleasePolicy.Describe(RaidBundleReleaseReason.LowFreeCommit));
        Assert.Equal("the next raid would leave too little video memory free", RaidBundleReleasePolicy.Describe(RaidBundleReleaseReason.LowFreeVideoMemory));
        Assert.Equal("the memory could not be read", RaidBundleReleasePolicy.Describe(RaidBundleReleaseReason.MemoryUnknown));
        Assert.Equal("kept", RaidBundleReleasePolicy.Describe(RaidBundleReleaseReason.Keep));
        Assert.Equal("kept", RaidBundleReleasePolicy.Describe((RaidBundleReleaseReason)77));
    }

    [Fact]
    public void ACommitThatIsNoLimitIsNeverTheDecidingValue()
    {
        // -1 is "not a limit or unknown": RAM and video memory decide alone, in every need.
        foreach (var need in new[] { Unmeasured, new RaidBundleNeed(0, 0, 0), new RaidBundleNeed(30 * GB, 30 * GB, 30 * GB) })
        {
            Assert.Equal(RaidBundleReleaseReason.Keep, Tightly(new RaidBundleMemory(40 * GB, -1, 40 * GB), need));
            Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(new RaidBundleMemory(0, -1, 40 * GB), need));
            Assert.Equal(RaidBundleReleaseReason.LowFreeVideoMemory, Tightly(new RaidBundleMemory(40 * GB, -1, 0), need));
            Assert.Equal(RaidBundleReleaseReason.LowFreeRam, Tightly(new RaidBundleMemory(0, -1, 0), need));
        }
    }
}

/// <summary>Whether free commit is a limit at all: only a page file with a fixed upper size is a wall.</summary>
public sealed class RaidBundlePageFileTests
{
    private const long MB = 1024L * 1024L;
    private const long GB = 1024L * MB;

    private static long Commit(long free, long currentBytes, params string[] lines) => RaidBundlePageFile.FreeCommit(free, currentBytes, lines);

    [Theory]
    [InlineData("?:\\pagefile.sys")]
    [InlineData("C:\\pagefile.sys")]
    [InlineData("C:\\pagefile.sys 0 0")]
    [InlineData("C:\\pagefile.sys 0 4096")]
    [InlineData("C:\\pagefile.sys 4096 0")]
    [InlineData("C:\\pagefile.sys 4096")]
    [InlineData("?:\\pagefile.sys 4096 8192")]
    [InlineData("C:\\pagefile.sys abc def")]
    [InlineData("C:\\pagefile.sys 1024 x")]
    [InlineData("C:\\pagefile.sys -5 -5")]
    [InlineData("C:\\pagefile.sys 1.5 2.5")]
    public void AManagedPageFileIsNoLimit(string line)
    {
        Assert.Equal(-1, Commit(5 * GB, 2 * GB, line));
    }

    [Fact]
    public void AFixedFileAtItsMaximumAddsNothing()
    {
        Assert.Equal(5 * GB, Commit(5 * GB, 16384 * MB, "C:\\pagefile.sys 16384 16384"));
    }

    [Fact]
    public void AFixedFileAddsWhatItMayStillGrowBy()
    {
        Assert.Equal(5 * GB + 24 * GB, Commit(5 * GB, 8 * GB, "C:\\pagefile.sys 8192 32768"));
    }

    [Fact]
    public void TwoFixedFilesAddUp()
    {
        Assert.Equal(GB + 5120 * MB, Commit(GB, GB, "C:\\pagefile.sys 1024 2048", "D:\\pagefile.sys 1024 4096"));
    }

    [Fact]
    public void OneManagedFileAmongFixedOnesMeansNoLimit()
    {
        Assert.Equal(-1, Commit(GB, GB, "C:\\pagefile.sys 1024 2048", "D:\\pagefile.sys", "E:\\pagefile.sys 1024 4096"));
        Assert.Equal(-1, Commit(GB, GB, "?:\\pagefile.sys", "D:\\pagefile.sys 1024 4096"));
    }

    [Fact]
    public void TabsExtraSpacesAndAPathWithASpaceAreRead()
    {
        Assert.Equal(GB + 1024 * MB, Commit(GB, 1024 * MB, "  C:\\pagefile.sys 	 1024   2048 "));
        Assert.Equal(GB + 1024 * MB, Commit(GB, 1024 * MB, "C:\\My Files\\pagefile.sys 1024 2048"));
    }

    [Fact]
    public void NullLinesAndAnEmptyListLeaveTheFreeCommitAsItStands()
    {
        Assert.Equal(7 * GB, RaidBundlePageFile.FreeCommit(7 * GB, 2 * GB, null));
        Assert.Equal(7 * GB, RaidBundlePageFile.FreeCommit(7 * GB, 0, new string[0]));
        Assert.Equal(7 * GB, RaidBundlePageFile.FreeCommit(7 * GB, 0, new[] { "", "   " }));
    }

    [Fact]
    public void BlankLinesAreSkipped()
    {
        Assert.Equal(GB + 1024 * MB, Commit(GB, 1024 * MB, "", "C:\\pagefile.sys 1024 2048", "   ", "	"));
    }

    [Fact]
    public void ANegativeFreeCommitStaysMinusOne()
    {
        Assert.Equal(-1, Commit(-1, GB, "C:\\pagefile.sys 1024 2048"));
        Assert.Equal(-1, RaidBundlePageFile.FreeCommit(-1, GB, null));
        Assert.Equal(-1, Commit(-5, GB));
    }

    [Fact]
    public void ACurrentSizeAboveTheMaximumAddsNothing()
    {
        Assert.Equal(5 * GB, Commit(5 * GB, 10 * GB, "C:\\pagefile.sys 1024 2048"));
    }

    [Fact]
    public void ANegativeCurrentSizeCountsAsNone()
    {
        Assert.Equal(5 * GB + 2048 * MB, Commit(5 * GB, -4 * GB, "C:\\pagefile.sys 1024 2048"));
    }

    [Fact]
    public void AZeroFreeCommitIsStillALimit()
    {
        Assert.Equal(0, Commit(0, GB, "C:\\pagefile.sys 1024 1024"));
        Assert.Equal(1024 * MB, Commit(0, 0, "C:\\pagefile.sys 1024 1024"));
    }
}
