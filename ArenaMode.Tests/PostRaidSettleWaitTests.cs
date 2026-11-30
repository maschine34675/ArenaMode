using ArenaMode.Session;

namespace ArenaMode.Tests;

/// <summary>
/// The Unity-free client side of the PitFireTeam post-raid wait: when to wait (cap, one pass, nothing
/// pending), how the wait runs (no blocking, abort at every poll) and that a cancelled wait never starts.
/// The static seams (delay, status sink, epoch, one-pass mark) are shared state, hence the serial
/// collection and the reset in every test.
/// </summary>
[Collection(ArenaContextSerialCollection.Name)]
public class PostRaidSettleWaitTests : IDisposable
{
    private readonly List<TimeSpan> _delays = new();
    private readonly List<string> _status = new();
    private readonly Func<TimeSpan, Task> _realDelay = ArenaPostRaidSettleWait.DelayAsync;

    public PostRaidSettleWaitTests()
    {
        ArenaPostRaidSettleWait.RevokeOnePass();
        ArenaPostRaidSettleWait.DelayAsync = slice =>
        {
            _delays.Add(slice);
            return Task.CompletedTask;
        };
        ArenaPostRaidSettleWait.StatusSink = _status.Add;
    }

    public void Dispose()
    {
        ArenaPostRaidSettleWait.RevokeOnePass();
        ArenaPostRaidSettleWait.DelayAsync = _realDelay;
        ArenaPostRaidSettleWait.StatusSink = null;
    }

    private static TimeSpan? Plan(int? remaining, bool second = false, bool pending = false, bool armed = false,
        bool ordinary = false)
        => ArenaPostRaidSettleWait.Plan(remaining, second, pending, armed, ordinary);

    [Fact]
    public void ThePlanWaitsOnlyForAPositiveRemainingTimeInsideTheCapPlusTheMargin()
    {
        Assert.Equal(45000, ArenaPostRaidSettleWait.CapMs);
        Assert.Null(Plan(null));
        Assert.Null(Plan(0));
        Assert.Null(Plan(-5));
        Assert.Equal(TimeSpan.FromMilliseconds(1001), Plan(1));
        Assert.Equal(TimeSpan.FromMilliseconds(31000), Plan(30000));
        // The cap is on the TOTAL (remaining plus margin): the edge is accepted, one millisecond more refused.
        Assert.Equal(TimeSpan.FromMilliseconds(45000), Plan(45000 - ArenaPostRaidSettleWait.MarginMs));
        Assert.Null(Plan(45000 - ArenaPostRaidSettleWait.MarginMs + 1));
        Assert.Null(Plan(45000));
        Assert.Null(Plan(int.MaxValue));
        Assert.Null(Plan(int.MaxValue - 500));
    }

    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    public void ThePlanNeverWaitsOnASecondPassOrWithAnArmOrOrdinaryLifecycleInPlay(
        bool second, bool pending, bool armed, bool ordinary)
    {
        Assert.NotNull(Plan(10000));
        Assert.Null(Plan(10000, second, pending, armed, ordinary));
    }

    [Fact]
    public void TheOnePassMarkIsConsumedByTheFirstCallAndBoundToTheExactSettings()
    {
        var settings = new object();
        Assert.False(ArenaPostRaidSettleWait.ConsumeOnePass(settings));

        ArenaPostRaidSettleWait.AllowOnePass(settings);
        Assert.True(ArenaPostRaidSettleWait.ConsumeOnePass(settings));
        Assert.False(ArenaPostRaidSettleWait.ConsumeOnePass(settings));

        // Another call that gets there first consumes the mark without inheriting it.
        ArenaPostRaidSettleWait.AllowOnePass(settings);
        Assert.False(ArenaPostRaidSettleWait.ConsumeOnePass(new object()));
        Assert.False(ArenaPostRaidSettleWait.ConsumeOnePass(settings));

        ArenaPostRaidSettleWait.AllowOnePass(settings);
        ArenaPostRaidSettleWait.RevokeOnePass();
        Assert.False(ArenaPostRaidSettleWait.ConsumeOnePass(settings));
    }

    [Fact]
    public void SupersedingChangesTheEpochSoOlderWaitersCanSeeIt()
    {
        int epoch = ArenaPostRaidSettleWait.CurrentEpoch;
        Assert.True(ArenaPostRaidSettleWait.IsCurrent(epoch));
        int next = ArenaPostRaidSettleWait.Supersede();
        Assert.NotEqual(epoch, next);
        Assert.False(ArenaPostRaidSettleWait.IsCurrent(epoch));
        Assert.True(ArenaPostRaidSettleWait.IsCurrent(next));
    }

    [Fact]
    public async Task TheWaitRunsInPollSlicesThatSumToTheTotalAndShowsTheCountdown()
    {
        Assert.True(await ArenaPostRaidSettleWait.WaitAsync(TimeSpan.FromMilliseconds(3500), () => false));
        Assert.Equal(new[] { 1000.0, 1000.0, 1000.0, 500.0 }, _delays.Select(d => d.TotalMilliseconds));
        Assert.Equal(TimeSpan.FromMilliseconds(3500), _delays.Aggregate(TimeSpan.Zero, (a, b) => a + b));
        Assert.Equal(4, _status.Count);
        Assert.Contains("4 s", _status[0]);
        Assert.Contains("1 s", _status[^1]);
    }

    [Fact]
    public async Task TheWaitNeverBlocksTheCallingThread()
    {
        // The delay is a genuine asynchronous gap: the call returns an incomplete task, and nothing runs
        // (and no thread sleeps) until the delay completes.
        var gate = new TaskCompletionSource();
        ArenaPostRaidSettleWait.DelayAsync = _ => gate.Task;
        var wait = ArenaPostRaidSettleWait.WaitAsync(TimeSpan.FromMilliseconds(500), () => false);
        Assert.False(wait.IsCompleted);
        gate.SetResult();
        Assert.True(await wait);
    }

    [Fact]
    public async Task AnAbortBeforeOrBetweenSlicesEndsTheWaitWithoutFurtherDelay()
    {
        Assert.False(await ArenaPostRaidSettleWait.WaitAsync(TimeSpan.FromSeconds(10), () => true));
        Assert.Empty(_delays);

        int polls = 0;
        Assert.False(await ArenaPostRaidSettleWait.WaitAsync(TimeSpan.FromSeconds(10), () => ++polls > 3));
        Assert.Equal(3, _delays.Count);

        // An abort that happens during the very last slice still wins at the end.
        bool aborted = false;
        ArenaPostRaidSettleWait.DelayAsync = _ =>
        {
            aborted = true;
            return Task.CompletedTask;
        };
        Assert.False(await ArenaPostRaidSettleWait.WaitAsync(TimeSpan.FromMilliseconds(500), () => aborted));
    }

    [Fact]
    public async Task ACompletedWaitStartsExactlyOnceWithTheOnePassMarkSetOnlyDuringTheCall()
    {
        var settings = new object();
        int starts = 0;
        bool? marked = null;
        var result = await ArenaPostRaidSettleWait.WaitThenStartAsync(TimeSpan.FromSeconds(2), () => false, settings,
            () =>
            {
                starts++;
                marked = ArenaPostRaidSettleWait.ConsumeOnePass(settings);
                return Task.FromResult(42);
            },
            () => new InvalidOperationException("must not abort"));
        Assert.Equal(42, result);
        Assert.Equal(1, starts);
        Assert.True(marked);
        Assert.False(ArenaPostRaidSettleWait.ConsumeOnePass(settings));
    }

    [Fact]
    public async Task AnAbortedWaitThrowsTheCancellationAndNeverStarts()
    {
        int starts = 0;
        var settings = new object();
        int polls = 0;
        var failure = await Assert.ThrowsAsync<OperationCanceledException>(() =>
            ArenaPostRaidSettleWait.WaitThenStartAsync<int>(TimeSpan.FromSeconds(10), () => ++polls > 2, settings,
                () =>
                {
                    starts++;
                    return Task.FromResult(1);
                },
                () => new OperationCanceledException("wait cancelled")));
        Assert.Equal("wait cancelled", failure.Message);
        Assert.Equal(0, starts);
        Assert.False(ArenaPostRaidSettleWait.ConsumeOnePass(settings));
    }

    [Fact]
    public async Task AFailedOrThrowingStartLeavesNoOnePassMarkBehind()
    {
        var settings = new object();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ArenaPostRaidSettleWait.WaitThenStartAsync<int>(TimeSpan.FromSeconds(1), () => false, settings,
                () => throw new InvalidOperationException("synchronous failure"),
                () => new OperationCanceledException()));
        Assert.False(ArenaPostRaidSettleWait.ConsumeOnePass(settings));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            ArenaPostRaidSettleWait.WaitThenStartAsync<int>(TimeSpan.FromSeconds(1), () => false, settings,
                () => Task.FromException<int>(new InvalidOperationException("refused as today")),
                () => new OperationCanceledException()));
        Assert.False(ArenaPostRaidSettleWait.ConsumeOnePass(settings));
    }

    [Fact]
    public async Task TheSecondPassCanNeverWaitAgainSoReEntryIsBounded()
    {
        // Emulates Harmony: the start callback re-enters the "Prefix", which consumes the mark and plans.
        var settings = new object();
        int waits = 0;
        int passes = 0;

        async Task<int> Prefix(object s)
        {
            passes++;
            bool second = ArenaPostRaidSettleWait.ConsumeOnePass(s);
            // The server keeps reporting a remaining window on every ping.
            var plan = ArenaPostRaidSettleWait.Plan(20000, second, false, false, false);
            if (plan is not { } total)
                return passes;
            waits++;
            return await ArenaPostRaidSettleWait.WaitThenStartAsync(total, () => false, s, () => Prefix(s),
                () => new OperationCanceledException());
        }

        Assert.Equal(2, await Prefix(settings));
        Assert.Equal(1, waits);
        Assert.Equal(2, passes);
    }

    [Fact]
    public async Task AFailingStatusSinkNeverFailsTheWait()
    {
        ArenaPostRaidSettleWait.StatusSink = _ => throw new InvalidOperationException("no screen");
        Assert.True(await ArenaPostRaidSettleWait.WaitAsync(TimeSpan.FromSeconds(2), () => false));
        Assert.Equal(2, _delays.Count);
    }
}
