using ArenaMode.Performance;
using Xunit;

namespace ArenaMode.Tests;

/// <summary>
/// The ledger behind the Arena raid bundle release (docs/reviews/RAID-BUNDLE-RELEASE-20261130.md): the bundle holds of
/// each raid world are kept until that world is gone and are then released exactly once. The hooks and the game types
/// are not here; they are in tools/RaidBundleReleaseChecks.
/// </summary>
public sealed class RaidBundleHoldLedgerTests
{
    private sealed class HoldWorld
    {
        public bool Gone;
        public string Name = "";
    }

    /// <summary>Equal by name on purpose: two distinct tokens that compare equal must both be kept.</summary>
    private sealed class HoldToken
    {
        public string Name = "";
        public bool Finished;
        public bool Released;
        public bool ThrowOnRelease;
        public bool ThrowOnCost;
        public bool ThrowOnFinished;
        public int Cost = 1;
        public int ReleaseCalls;
        public override bool Equals(object other) => other is HoldToken t && t.Name == Name;
        public override int GetHashCode() => Name.GetHashCode();
    }

    private sealed class Rig
    {
        public readonly RaidBundleHoldLedger<HoldWorld, HoldToken> Ledger;
        public readonly List<HoldToken> ReleaseOrder = new();
        public readonly List<HoldToken> Seen = new();
        public bool ThrowInReleased;

        /// <summary>With <paramref name="withCost"/> the ledger asks the token for its cost, as the game's one does for its bundle count.</summary>
        public Rig(bool withCost = false)
        {
            Ledger = new RaidBundleHoldLedger<HoldWorld, HoldToken>(
                world => world.Gone,
                token => token.ThrowOnFinished ? throw new InvalidOperationException("finished unreadable") : token.Finished,
                token => token.Released,
                token =>
                {
                    token.ReleaseCalls++;
                    if (token.ThrowOnRelease) throw new InvalidOperationException("release failed");
                    token.Released = true;
                    ReleaseOrder.Add(token);
                },
                withCost ? token => token.ThrowOnCost ? throw new InvalidOperationException("cost failed") : token.Cost : null);
        }

        /// <summary>A call of the ledger; <paramref name="release"/> is the caller's request to begin the oldest raid's release.</summary>
        public RaidBundleHoldSummary Tick(float now, bool release = true, bool paused = false) => Ledger.Tick(now, release, paused, token =>
        {
            Seen.Add(token);
            if (ThrowInReleased) throw new InvalidOperationException("released callback failed");
        });

        /// <summary>The number of releases of each of the next <paramref name="ticks"/> ticks (summaries are dropped).</summary>
        public List<int> ReleasesPerTick(int ticks, float now)
        {
            var steps = new List<int>();
            for (int i = 0; i < ticks; i++)
            {
                int before = ReleaseOrder.Count;
                Tick(now + i);
                steps.Add(ReleaseOrder.Count - before);
            }
            return steps;
        }

        /// <summary>The ticks before the one that may release; each must report nothing.</summary>
        public void TickToBeforeSettle(float now)
        {
            for (int i = 0; i < RaidBundleHoldLedger<HoldWorld, HoldToken>.SettleTicks - 1; i++)
                Assert.Null(Tick(now));
        }
    }

    private static HoldToken Token(string name, bool finished = true) => new() { Name = name, Finished = finished };

    private static HoldWorld Tracked(Rig rig, string name = "raid")
    {
        var world = new HoldWorld { Name = name };
        rig.Ledger.Track(world);
        return world;
    }

    [Fact]
    public void AnUntrackedWorldCapturesNothing()
    {
        var rig = new Rig();
        var world = new HoldWorld();
        Assert.False(rig.Ledger.Add(world, Token("a"), RaidBundleHoldSource.SlotView));
        Assert.Equal(0, rig.Ledger.HeldFor(world));
        Assert.True(rig.Ledger.IsEmpty);
        Assert.False(rig.Ledger.Add(null, Token("b"), RaidBundleHoldSource.SlotView));
    }

    [Fact]
    public void ANullTokenIsNotKept()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        Assert.False(rig.Ledger.Add(world, null, RaidBundleHoldSource.SlotView));
        Assert.Equal(0, rig.Ledger.HeldFor(world));
    }

    [Fact]
    public void ANullOrGoneWorldIsNotTracked()
    {
        var rig = new Rig();
        rig.Ledger.Track(null);
        rig.Ledger.Track(new HoldWorld { Gone = true });
        Assert.True(rig.Ledger.IsEmpty);
    }

    [Fact]
    public void NothingIsReleasedWhileTheWorldLives()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        for (int i = 0; i < 3; i++) Assert.True(rig.Ledger.Add(world, Token("t" + i), RaidBundleHoldSource.SlotView));
        for (int i = 0; i < 50; i++) Assert.Null(rig.Tick(100f + i * 10f));
        Assert.Empty(rig.ReleaseOrder);
        Assert.Equal(3, rig.Ledger.HeldFor(world));
        Assert.False(rig.Ledger.IsEmpty);
    }

    [Fact]
    public void ReleaseWaitsForTheSettleTicksAfterTheWorldIsGone()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var token = Token("a");
        rig.Ledger.Add(world, token, RaidBundleHoldSource.SlotView);
        rig.Tick(1f);
        world.Gone = true;
        rig.TickToBeforeSettle(2f);
        Assert.Equal(0, token.ReleaseCalls);
        var summary = rig.Tick(2f);
        Assert.Equal(1, token.ReleaseCalls);
        Assert.NotNull(summary);
        Assert.Equal(1, summary.Released);
        Assert.True(rig.Ledger.IsEmpty);
    }

    [Fact]
    public void TokensAreReleasedInTheOrderTheyWereKeptAndExactlyOnce()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var tokens = new[] { Token("c"), Token("a"), Token("b") };
        foreach (var t in tokens) rig.Ledger.Add(world, t, RaidBundleHoldSource.SlotView);
        world.Gone = true;
        rig.TickToBeforeSettle(5f);
        Assert.NotNull(rig.Tick(5f));
        for (int i = 0; i < 10; i++) Assert.Null(rig.Tick(6f + i));
        Assert.Equal(tokens, rig.ReleaseOrder);
        Assert.Equal(tokens, rig.Seen);
        Assert.All(tokens, t => Assert.Equal(1, t.ReleaseCalls));
    }

    [Fact]
    public void AtMostTheBudgetIsReleasedPerTickAndTheRestFollows()
    {
        int budget = RaidBundleHoldLedger<HoldWorld, HoldToken>.ReleasesPerTick;
        var rig = new Rig();
        var world = Tracked(rig);
        var tokens = Enumerable.Range(0, budget * 2 + 5).Select(i => Token("t" + i)).ToList();
        foreach (var t in tokens) rig.Ledger.Add(world, t, RaidBundleHoldSource.SlotView);
        world.Gone = true;
        rig.TickToBeforeSettle(1f);

        Assert.Null(rig.Tick(1f));
        Assert.Equal(budget, rig.ReleaseOrder.Count);
        Assert.Equal(tokens.Take(budget), rig.ReleaseOrder);
        Assert.Null(rig.Tick(1.1f));
        Assert.Equal(budget * 2, rig.ReleaseOrder.Count);
        var summary = rig.Tick(1.2f);
        Assert.NotNull(summary);
        Assert.Equal(budget * 2 + 5, rig.ReleaseOrder.Count);
        Assert.Equal(tokens, rig.ReleaseOrder);
        Assert.Equal(budget * 2 + 5, summary.Released);
        Assert.Null(rig.Tick(1.3f));
        Assert.True(rig.Ledger.IsEmpty);
        Assert.All(tokens, t => Assert.Equal(1, t.ReleaseCalls));
    }

    [Fact]
    public void AnUnfinishedTokenIsKeptAndReleasedOnceItFinishes()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var unfinished = Token("u", finished: false);
        var finished = Token("f");
        rig.Ledger.Add(world, unfinished, RaidBundleHoldSource.SlotView);
        rig.Ledger.Add(world, finished, RaidBundleHoldSource.SlotView);
        world.Gone = true;
        rig.TickToBeforeSettle(10f);
        Assert.Null(rig.Tick(10f));
        Assert.Equal(1, finished.ReleaseCalls);
        Assert.Equal(0, unfinished.ReleaseCalls);
        for (int i = 0; i < 5; i++) Assert.Null(rig.Tick(11f + i));
        Assert.Equal(0, unfinished.ReleaseCalls);
        Assert.False(rig.Ledger.IsEmpty);

        unfinished.Finished = true;
        var summary = rig.Tick(20f);
        Assert.Equal(1, unfinished.ReleaseCalls);
        Assert.NotNull(summary);
        Assert.Equal(2, summary.Released);
        Assert.Equal(0, summary.Abandoned);
        Assert.Equal(10f, summary.Seconds);
    }

    [Fact]
    public void ATokenWhoseFinishedStateCannotBeReadCountsAsFailedOnceAndSettles()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var bad = Token("bad"); bad.ThrowOnFinished = true;
        var good = Token("good");
        rig.Ledger.Add(world, bad, RaidBundleHoldSource.SlotView);
        rig.Ledger.Add(world, good, RaidBundleHoldSource.SlotView);
        world.Gone = true;
        rig.TickToBeforeSettle(1f);
        var summary = rig.Tick(1f);
        Assert.NotNull(summary);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(1, summary.Released);
        Assert.Equal(0, bad.ReleaseCalls);
        Assert.Equal(new[] { good }, rig.ReleaseOrder);
        Assert.Equal(summary.Captured, summary.Released + summary.AlreadyReleased + summary.Abandoned + summary.Failed);
        Assert.True(rig.Ledger.IsEmpty);
        for (int i = 0; i < 5; i++) Assert.Null(rig.Tick(2f + i));
        Assert.Equal(0, bad.ReleaseCalls);
    }

    [Fact]
    public void AnExpiredUnfinishedTokenIsAbandonedInALaterTickWhenThisTicksBudgetIsSpent()
    {
        int budget = RaidBundleHoldLedger<HoldWorld, HoldToken>.ReleasesPerTick;
        float limit = RaidBundleHoldLedger<HoldWorld, HoldToken>.UnfinishedLimitSeconds;
        var rig = new Rig();
        var world = Tracked(rig);
        var finished = Enumerable.Range(0, budget + 8).Select(i => Token("f" + i)).ToList();
        var unfinished = Token("u", finished: false);
        foreach (var t in finished) rig.Ledger.Add(world, t, RaidBundleHoldSource.SlotView);
        rig.Ledger.Add(world, unfinished, RaidBundleHoldSource.SlotView);
        world.Gone = true;
        float now = 10f;
        rig.TickToBeforeSettle(now);
        // The settle tick comes long after the limit: the unfinished token is expired, but the budget goes to the finished ones first.
        Assert.Null(rig.Tick(now + limit + 40f));
        Assert.Equal(budget, rig.ReleaseOrder.Count);
        Assert.False(rig.Ledger.IsEmpty);
        var summary = rig.Tick(now + limit + 41f);
        Assert.NotNull(summary);
        Assert.Equal(budget + 8, summary.Released);
        Assert.Equal(1, summary.Abandoned);
        Assert.Equal(0, unfinished.ReleaseCalls);
        Assert.True(rig.Ledger.IsEmpty);
    }

    [Fact]
    public void ALoadCountedAfterTheWorldWasNoticedGoneIsIgnored()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var waiting = Token("waiting", finished: false);
        rig.Ledger.Add(world, waiting, RaidBundleHoldSource.SlotView);
        rig.Ledger.CountLoad(world, true);
        world.Gone = true;
        Assert.Null(rig.Tick(1f)); // notices it; the unfinished token keeps the list
        rig.Ledger.CountLoad(world, true);
        rig.Ledger.CountLoad(world, false);
        rig.TickToBeforeSettle(2f);
        waiting.Finished = true;
        var summary = rig.Tick(3f);
        Assert.NotNull(summary);
        Assert.Equal(1, summary.LoadsSeen);
        Assert.Equal(1, summary.TokensSeen);
    }

    [Fact]
    public void AnUnfinishedTokenIsAbandonedAtTheLimitWithoutARelease()
    {
        float limit = RaidBundleHoldLedger<HoldWorld, HoldToken>.UnfinishedLimitSeconds;
        var rig = new Rig();
        var world = Tracked(rig);
        var unfinished = Token("u", finished: false);
        rig.Ledger.Add(world, unfinished, RaidBundleHoldSource.SlotView);
        world.Gone = true;
        rig.TickToBeforeSettle(100f);
        Assert.Null(rig.Tick(100f));
        Assert.Null(rig.Tick(100f + limit - 0.5f));
        Assert.False(rig.Ledger.IsEmpty);
        var summary = rig.Tick(100f + limit);
        Assert.NotNull(summary);
        Assert.Equal(1, summary.Abandoned);
        Assert.Equal(0, summary.Released);
        Assert.Equal(0, unfinished.ReleaseCalls);
        Assert.False(unfinished.Released);
        Assert.True(rig.Ledger.IsEmpty);
        Assert.Equal(limit, summary.Seconds);
    }

    [Fact]
    public void AFinishedTokenIsReleasedEvenAfterTheLimit()
    {
        float limit = RaidBundleHoldLedger<HoldWorld, HoldToken>.UnfinishedLimitSeconds;
        var rig = new Rig();
        var world = Tracked(rig);
        var token = Token("u", finished: false);
        rig.Ledger.Add(world, token, RaidBundleHoldSource.SlotView);
        world.Gone = true;
        rig.TickToBeforeSettle(0f);
        Assert.Null(rig.Tick(0f));
        token.Finished = true;
        var summary = rig.Tick(limit + 5f);
        Assert.Equal(1, token.ReleaseCalls);
        Assert.Equal(1, summary.Released);
        Assert.Equal(0, summary.Abandoned);
    }

    [Fact]
    public void ATokenSomebodyElseReleasedIsLeftAlone()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var token = Token("a");
        Assert.True(rig.Ledger.Add(world, token, RaidBundleHoldSource.SlotView));
        token.Released = true; // released by the game after we kept it
        world.Gone = true;
        rig.TickToBeforeSettle(3f);
        var summary = rig.Tick(3f);
        Assert.Equal(0, token.ReleaseCalls);
        Assert.Empty(rig.Seen);
        Assert.Equal(1, summary.AlreadyReleased);
        Assert.Equal(0, summary.Released);
    }

    [Fact]
    public void ATokenThatIsAlreadyReleasedIsNotKept()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var token = Token("a");
        token.Released = true;
        Assert.False(rig.Ledger.Add(world, token, RaidBundleHoldSource.ReplacedPoolToken));
        Assert.Equal(0, rig.Ledger.HeldFor(world));
    }

    [Fact]
    public void ADuplicateTokenIsKeptOnceAndTwoDistinctEqualOnesAreKeptBoth()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var token = Token("a");
        Assert.True(rig.Ledger.Add(world, token, RaidBundleHoldSource.SlotView));
        Assert.False(rig.Ledger.Add(world, token, RaidBundleHoldSource.SlotView));
        Assert.False(rig.Ledger.Add(world, token, RaidBundleHoldSource.ReplacedPoolToken));
        Assert.Equal(1, rig.Ledger.HeldFor(world));
        var twin = Token("a");
        Assert.True(token.Equals(twin) && !ReferenceEquals(token, twin));
        Assert.True(rig.Ledger.Add(world, twin, RaidBundleHoldSource.SlotView));
        Assert.Equal(2, rig.Ledger.HeldFor(world));
        world.Gone = true;
        rig.TickToBeforeSettle(1f);
        var summary = rig.Tick(1f);
        Assert.Equal(2, summary.Released);
        Assert.Equal(1, token.ReleaseCalls);
        Assert.Equal(1, twin.ReleaseCalls);
        Assert.Equal(2, summary.CapturedSlotViews);
        Assert.Equal(0, summary.CapturedPoolTokens);
    }

    [Fact]
    public void WhenTwoWorldsAreAliveOnlyTheGoneOneIsReleased()
    {
        var rig = new Rig();
        var a = Tracked(rig, "a");
        var b = Tracked(rig, "b");
        var a1 = Token("a1"); var a2 = Token("a2"); var b1 = Token("b1");
        rig.Ledger.Add(a, a1, RaidBundleHoldSource.SlotView);
        rig.Ledger.Add(b, b1, RaidBundleHoldSource.SlotView);
        rig.Ledger.Add(a, a2, RaidBundleHoldSource.SlotView);
        a.Gone = true;
        rig.TickToBeforeSettle(1f);
        var summary = rig.Tick(1f);
        Assert.NotNull(summary);
        Assert.Equal(2, summary.Released);
        Assert.Equal(new[] { a1, a2 }, rig.ReleaseOrder);
        Assert.Equal(0, b1.ReleaseCalls);
        Assert.Equal(1, rig.Ledger.HeldFor(b));
        Assert.False(rig.Ledger.IsEmpty);
        for (int i = 0; i < 20; i++) Assert.Null(rig.Tick(2f + i));
        Assert.Equal(0, b1.ReleaseCalls);

        b.Gone = true;
        rig.TickToBeforeSettle(30f);
        var second = rig.Tick(30f);
        Assert.Equal(1, second.Released);
        Assert.Equal(1, b1.ReleaseCalls);
        Assert.Equal(1, a1.ReleaseCalls);
    }

    [Fact]
    public void AddingAfterTheWorldIsGoneIsRefusedEvenBeforeTheNextTick()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        world.Gone = true;
        Assert.False(rig.Ledger.Add(world, Token("late"), RaidBundleHoldSource.SlotView));
        rig.Tick(1f); // notices it
        Assert.False(rig.Ledger.Add(world, Token("later"), RaidBundleHoldSource.SlotView));
        Assert.Equal(0, rig.Ledger.HeldFor(world));
    }

    [Fact]
    public void AReleaseThatThrowsIsCountedOnceAndNeverRetried()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var bad = Token("bad"); bad.ThrowOnRelease = true;
        var good = Token("good");
        rig.Ledger.Add(world, bad, RaidBundleHoldSource.SlotView);
        rig.Ledger.Add(world, good, RaidBundleHoldSource.SlotView);
        world.Gone = true;
        rig.TickToBeforeSettle(1f);
        var summary = rig.Tick(1f);
        Assert.NotNull(summary);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(1, summary.Released);
        Assert.Equal(1, bad.ReleaseCalls);
        Assert.Equal(1, good.ReleaseCalls);
        Assert.Equal(new[] { good }, rig.Seen);
        for (int i = 0; i < 10; i++) Assert.Null(rig.Tick(2f + i));
        Assert.Equal(1, bad.ReleaseCalls);
    }

    [Fact]
    public void AThrowingReleaseDoesNotStopTheTokensAfterIt()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var tokens = Enumerable.Range(0, 6).Select(i => Token("t" + i)).ToList();
        tokens[2].ThrowOnRelease = true;
        foreach (var t in tokens) rig.Ledger.Add(world, t, RaidBundleHoldSource.SlotView);
        world.Gone = true;
        rig.TickToBeforeSettle(1f);
        var summary = rig.Tick(1f);
        Assert.Equal(5, summary.Released);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(tokens.Where((_, i) => i != 2), rig.ReleaseOrder);
    }

    [Fact]
    public void TheSummaryCountsEveryKindOfOutcome()
    {
        float limit = RaidBundleHoldLedger<HoldWorld, HoldToken>.UnfinishedLimitSeconds;
        var rig = new Rig();
        var world = Tracked(rig);
        var slot1 = Token("s1"); var slot2 = Token("s2"); var pool = Token("p");
        var already = Token("already"); var unfinished = Token("u", finished: false);
        var bad = Token("bad"); bad.ThrowOnRelease = true;
        rig.Ledger.Add(world, slot1, RaidBundleHoldSource.SlotView);
        rig.Ledger.Add(world, slot2, RaidBundleHoldSource.SlotView);
        rig.Ledger.Add(world, pool, RaidBundleHoldSource.ReplacedPoolToken);
        rig.Ledger.Add(world, already, RaidBundleHoldSource.SlotView);
        rig.Ledger.Add(world, unfinished, RaidBundleHoldSource.ReplacedPoolToken);
        rig.Ledger.Add(world, bad, RaidBundleHoldSource.SlotView);
        rig.Ledger.CountLoad(world, true);
        rig.Ledger.CountLoad(world, true);
        rig.Ledger.CountLoad(world, false);
        already.Released = true;
        world.Gone = true;
        rig.TickToBeforeSettle(10f);
        Assert.Null(rig.Tick(10f));
        var summary = rig.Tick(10f + limit);
        Assert.NotNull(summary);
        Assert.Equal(4, summary.CapturedSlotViews); // slot1, slot2, already, bad
        Assert.Equal(2, summary.CapturedPoolTokens);
        Assert.Equal(6, summary.Captured);
        Assert.Equal(3, summary.Released);
        Assert.Equal(1, summary.AlreadyReleased);
        Assert.Equal(1, summary.Abandoned);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(3, summary.LoadsSeen);
        Assert.Equal(2, summary.TokensSeen);
        Assert.Equal(limit, summary.Seconds);
        Assert.Equal(summary.Captured, summary.Released + summary.AlreadyReleased + summary.Abandoned + summary.Failed);
    }

    [Fact]
    public void IsEmptyFollowsTheEntries()
    {
        var rig = new Rig();
        Assert.True(rig.Ledger.IsEmpty);
        var world = Tracked(rig);
        Assert.False(rig.Ledger.IsEmpty);
        rig.Ledger.Track(world); // repeated: still one entry
        world.Gone = true;
        rig.TickToBeforeSettle(1f);
        Assert.False(rig.Ledger.IsEmpty);
        var summary = rig.Tick(1f);
        Assert.NotNull(summary);
        Assert.True(rig.Ledger.IsEmpty);
        Assert.Null(rig.Tick(2f));
    }

    [Fact]
    public void AnEntryWithoutTokensStillReportsWhatWasSeen()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        rig.Ledger.CountLoad(world, true);
        rig.Ledger.CountLoad(world, false);
        rig.Ledger.CountLoad(world, false);
        rig.Ledger.CountLoad(new HoldWorld(), true); // untracked: ignored
        rig.Ledger.CountLoad(null, true);
        world.Gone = true;
        rig.TickToBeforeSettle(4f);
        var summary = rig.Tick(4f);
        Assert.NotNull(summary);
        Assert.Equal(3, summary.LoadsSeen);
        Assert.Equal(1, summary.TokensSeen);
        Assert.Equal(0, summary.Captured);
        Assert.Equal(0, summary.Released);
    }

    [Fact]
    public void ASilentTokenHookShowsAsLoadsWithoutTokens()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        for (int i = 0; i < 4; i++) rig.Ledger.CountLoad(world, false);
        world.Gone = true;
        rig.TickToBeforeSettle(1f);
        var summary = rig.Tick(1f);
        Assert.Equal(4, summary.LoadsSeen);
        Assert.Equal(0, summary.TokensSeen);
    }

    [Fact]
    public void AtMostOneSummaryPerTickAndTheNextRaidsListIsNotLost()
    {
        var rig = new Rig();
        var a = Tracked(rig, "a");
        var b = Tracked(rig, "b");
        var a1 = Token("a1"); var b1 = Token("b1"); var b2 = Token("b2");
        rig.Ledger.Add(a, a1, RaidBundleHoldSource.SlotView);
        rig.Ledger.Add(b, b1, RaidBundleHoldSource.SlotView);
        rig.Ledger.Add(b, b2, RaidBundleHoldSource.ReplacedPoolToken);
        a.Gone = true;
        b.Gone = true;

        var summaries = new List<RaidBundleHoldSummary>();
        int firstAt = -1;
        for (int i = 0; i < 12; i++)
        {
            var summary = rig.Tick(1f + i);
            if (summary == null) continue;
            if (firstAt < 0) firstAt = i;
            summaries.Add(summary);
            if (summaries.Count == 1)
            {
                // The first raid's summary comes alone; the second raid's holds wait for later calls.
                Assert.Equal(1, summary.Released);
                Assert.Equal(0, b1.ReleaseCalls);
                Assert.Equal(0, b2.ReleaseCalls);
                Assert.False(rig.Ledger.IsEmpty);
            }
        }

        Assert.Equal(2, summaries.Count);
        Assert.Equal(1, summaries[0].Released);
        Assert.Equal(2, summaries[1].Released);
        Assert.Equal(1, a1.ReleaseCalls);
        Assert.Equal(1, b1.ReleaseCalls);
        Assert.Equal(1, b2.ReleaseCalls);
        Assert.True(rig.Ledger.IsEmpty);
    }

    [Fact]
    public void ARaidThatStartsWhileTheLastOnesHoldsStillWaitIsTrackedOnItsOwn()
    {
        var rig = new Rig();
        var first = Tracked(rig, "first");
        var waiting = Token("waiting", finished: false);
        rig.Ledger.Add(first, waiting, RaidBundleHoldSource.SlotView);
        first.Gone = true;
        rig.TickToBeforeSettle(1f);
        Assert.Null(rig.Tick(1f));

        var second = Tracked(rig, "second");
        var mine = Token("mine");
        Assert.True(rig.Ledger.Add(second, mine, RaidBundleHoldSource.SlotView));
        Assert.Equal(1, rig.Ledger.HeldFor(second));
        for (int i = 0; i < 5; i++) Assert.Null(rig.Tick(2f + i));
        Assert.Equal(0, mine.ReleaseCalls);
        Assert.Equal(0, waiting.ReleaseCalls);
    }

    [Fact]
    public void TheReleasedCallbackSeesOnlyTokensThatWereReallyReleased()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var ok = Token("ok"); var already = Token("already"); var bad = Token("bad"); bad.ThrowOnRelease = true;
        rig.Ledger.Add(world, ok, RaidBundleHoldSource.SlotView);
        rig.Ledger.Add(world, already, RaidBundleHoldSource.SlotView);
        rig.Ledger.Add(world, bad, RaidBundleHoldSource.SlotView);
        already.Released = true;
        world.Gone = true;
        rig.TickToBeforeSettle(1f);
        rig.Tick(1f);
        Assert.Equal(new[] { ok }, rig.Seen);
    }

    [Fact]
    public void AReleaseWithoutACallbackWorks()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var token = Token("a");
        rig.Ledger.Add(world, token, RaidBundleHoldSource.SlotView);
        world.Gone = true;
        for (int i = 0; i < RaidBundleHoldLedger<HoldWorld, HoldToken>.SettleTicks; i++) rig.Ledger.Tick(1f, true, false);
        Assert.Equal(1, token.ReleaseCalls);
    }

    private static List<HoldToken> Costly(Rig rig, HoldWorld world, string prefix, int count, int cost, bool finished = true)
    {
        var tokens = Enumerable.Range(0, count).Select(i => new HoldToken { Name = prefix + i, Cost = cost, Finished = finished }).ToList();
        foreach (var t in tokens) Assert.True(rig.Ledger.Add(world, t, RaidBundleHoldSource.SlotView));
        return tokens;
    }

    [Fact]
    public void OnlyTheOldestGoneRaidIsTouchedAndTheYoungerOneKeepsEveryHoldEvenWithBudgetLeft()
    {
        int budget = RaidBundleHoldLedger<HoldWorld, HoldToken>.ReleasesPerTick;
        var rig = new Rig();
        var a = Tracked(rig, "a");
        var b = Tracked(rig, "b");
        var aTokens = Costly(rig, a, "a", budget + 8, 1);
        var bTokens = Costly(rig, b, "b", budget + 8, 1);
        a.Gone = true; b.Gone = true;
        rig.TickToBeforeSettle(1f);

        Assert.Null(rig.Tick(1f));
        Assert.Equal(aTokens.Take(budget), rig.ReleaseOrder); // the second raid got nothing of this call's budget
        var first = rig.Tick(2f);                               // the first raid ends with 8 releases; 24 of the call's budget stay unspent
        Assert.NotNull(first);
        Assert.Equal(budget + 8, first.Released);
        Assert.Equal(aTokens, rig.ReleaseOrder);
        Assert.All(bTokens, t => Assert.Equal(0, t.ReleaseCalls));
        Assert.Equal(1, rig.Ledger.KeptRaids);
        Assert.Equal(budget + 8, rig.Ledger.KeptHolds);
        Assert.Null(rig.Tick(3f)); // the second raid begins in the next call
        Assert.Equal(aTokens.Concat(bTokens.Take(budget)), rig.ReleaseOrder);
        var second = rig.Tick(4f);
        Assert.NotNull(second);
        Assert.Equal(budget + 8, second.Released);
        Assert.Equal(aTokens.Concat(bTokens), rig.ReleaseOrder);
        Assert.All(aTokens.Concat(bTokens), t => Assert.Equal(1, t.ReleaseCalls));
    }

    [Fact]
    public void TheCostBudgetOfACallGoesToTheOldestGoneRaidAloneAndTheYoungerOneWaits()
    {
        var rig = new Rig(withCost: true);
        var a = Tracked(rig, "a");
        var b = Tracked(rig, "b");
        var aTokens = Costly(rig, a, "a", 2, 150);
        var aWaiting = Costly(rig, a, "w", 1, 150, finished: false)[0]; // keeps the first raid's list going
        var bTokens = Costly(rig, b, "b", 3, 150);
        a.Gone = true; b.Gone = true;
        rig.TickToBeforeSettle(1f);

        Assert.Null(rig.Tick(1f));
        Assert.Equal(new[] { aTokens[0], aTokens[1] }, rig.ReleaseOrder); // 100 of the cost budget are left, the second raid still gets none
        Assert.All(bTokens, t => Assert.Equal(0, t.ReleaseCalls));
        aWaiting.Finished = true;
        var first = rig.Tick(2f);
        Assert.NotNull(first);
        Assert.Equal(3, first.Released);
        Assert.Equal(new[] { aTokens[0], aTokens[1], aWaiting }, rig.ReleaseOrder);
        Assert.All(bTokens, t => Assert.Equal(0, t.ReleaseCalls));
        // 400 - 150 - 150 = 100 is left after two tokens: the third one may still pass it.
        var second = rig.Tick(3f);
        Assert.NotNull(second);
        Assert.Equal(3, second.Released);
        Assert.Equal(new[] { aTokens[0], aTokens[1], aWaiting }.Concat(bTokens), rig.ReleaseOrder);
    }

    [Fact]
    public void TheCostBudgetBoundsTheReleasesOfOneTick()
    {
        int cost = 150;
        int budget = RaidBundleHoldLedger<HoldWorld, HoldToken>.CostPerTick;
        int perTick = (budget + cost - 1) / cost; // the token that crosses the budget is still released
        var rig = new Rig(withCost: true);
        var world = Tracked(rig);
        var tokens = Costly(rig, world, "t", 10, cost);
        world.Gone = true;
        rig.TickToBeforeSettle(1f);
        var steps = rig.ReleasesPerTick(5, 1f);
        Assert.Equal(new[] { perTick, perTick, perTick, 10 - 3 * perTick, 0 }, steps);
        Assert.Equal(tokens, rig.ReleaseOrder);
        Assert.True(rig.Ledger.IsEmpty);
    }

    [Fact]
    public void OneTokenIsAlwaysAllowedEvenWhenItAloneExceedsTheCostBudget()
    {
        int budget = RaidBundleHoldLedger<HoldWorld, HoldToken>.CostPerTick;
        var rig = new Rig(withCost: true);
        var world = Tracked(rig);
        var big = Costly(rig, world, "big", 1, budget * 3)[0];
        var small = Costly(rig, world, "small", 2, 1);
        world.Gone = true;
        rig.TickToBeforeSettle(1f);
        Assert.Null(rig.Tick(1f));
        Assert.Equal(new[] { big }, rig.ReleaseOrder); // alone in this tick: it used the whole budget
        var summary = rig.Tick(2f);
        Assert.NotNull(summary);
        Assert.Equal(new[] { big, small[0], small[1] }, rig.ReleaseOrder);
        Assert.Equal(3, summary.Released);
    }

    [Fact]
    public void WithoutACostDelegateEveryTokenCostsOne()
    {
        int budget = RaidBundleHoldLedger<HoldWorld, HoldToken>.ReleasesPerTick;
        var rig = new Rig(); // no delegate: the huge Cost field is not asked for
        var world = Tracked(rig);
        var tokens = Costly(rig, world, "t", budget + 3, 1_000_000);
        world.Gone = true;
        rig.TickToBeforeSettle(1f);
        Assert.Null(rig.Tick(1f));
        Assert.Equal(tokens.Take(budget), rig.ReleaseOrder);
        Assert.NotNull(rig.Tick(2f));
        Assert.Equal(tokens, rig.ReleaseOrder);
    }

    [Fact]
    public void AThrowingCostDelegateCountsAFailureOnceAndIsNeverReleased()
    {
        var rig = new Rig(withCost: true);
        var world = Tracked(rig);
        var bad = Costly(rig, world, "bad", 1, 1)[0];
        bad.ThrowOnCost = true;
        var good = Costly(rig, world, "good", 2, 1);
        world.Gone = true;
        rig.TickToBeforeSettle(1f);
        var summary = rig.Tick(1f);
        Assert.NotNull(summary);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(2, summary.Released);
        Assert.Equal(0, bad.ReleaseCalls);
        Assert.Equal(good, rig.ReleaseOrder);
        Assert.Equal(summary.Captured, summary.Released + summary.AlreadyReleased + summary.Abandoned + summary.Failed);
        for (int i = 0; i < 5; i++) Assert.Null(rig.Tick(2f + i));
        Assert.Equal(0, bad.ReleaseCalls);
    }

    [Fact]
    public void AThrowingReleasedCallbackIsNoFailedReleaseAndTheTokenIsSettledOnce()
    {
        var rig = new Rig { ThrowInReleased = true };
        var world = Tracked(rig);
        var tokens = new[] { Token("a"), Token("b"), Token("c") };
        foreach (var t in tokens) rig.Ledger.Add(world, t, RaidBundleHoldSource.SlotView);
        world.Gone = true;
        rig.TickToBeforeSettle(1f);
        var summary = rig.Tick(1f);
        Assert.NotNull(summary);
        Assert.Equal(3, summary.Released);
        Assert.Equal(0, summary.Failed);
        Assert.Equal(3, summary.Captured);
        Assert.Equal(tokens, rig.Seen);       // every token reached the callback once, the ones after the throw too
        Assert.All(tokens, t => Assert.Equal(1, t.ReleaseCalls));
        for (int i = 0; i < 5; i++) Assert.Null(rig.Tick(2f + i));
        Assert.All(tokens, t => Assert.Equal(1, t.ReleaseCalls));
        Assert.Equal(tokens, rig.Seen);
        Assert.True(rig.Ledger.IsEmpty);
    }

    [Fact]
    public void AReleaseThatThrowsNeverReachesTheReleasedCallbackOrCountsAsReleased()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var bad = Token("bad"); bad.ThrowOnRelease = true;
        rig.Ledger.Add(world, bad, RaidBundleHoldSource.SlotView);
        world.Gone = true;
        rig.TickToBeforeSettle(1f);
        var summary = rig.Tick(1f);
        Assert.Equal(1, summary.Failed);
        Assert.Equal(0, summary.Released);
        Assert.Empty(rig.Seen);
        Assert.Equal(1, bad.ReleaseCalls);
    }

    private const int Settle = RaidBundleHoldLedger<HoldWorld, HoldToken>.SettleTicks;

    private static List<HoldToken> Added(Rig rig, HoldWorld world, string prefix, int count)
    {
        var tokens = Enumerable.Range(1, count).Select(i => Token(prefix + i)).ToList();
        foreach (var t in tokens) Assert.True(rig.Ledger.Add(world, t, RaidBundleHoldSource.SlotView));
        return tokens;
    }

    private static void AssertState(Rig rig, int keptRaids, int keptHolds, bool liveWorld, bool releasing)
    {
        Assert.Equal(keptRaids, rig.Ledger.KeptRaids);
        Assert.Equal(keptHolds, rig.Ledger.KeptHolds);
        Assert.Equal(liveWorld, rig.Ledger.HasLiveWorld);
        Assert.Equal(releasing, rig.Ledger.IsReleasing);
    }

    [Fact]
    public void AGoneRaidIsKeptForAnyNumberOfTicksWithoutARequest()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var tokens = Added(rig, world, "t", 3);
        world.Gone = true;
        for (int i = 0; i < 5000; i++) Assert.Null(rig.Tick(10f + i, release: false));
        Assert.Empty(rig.ReleaseOrder);
        Assert.All(tokens, t => Assert.Equal(0, t.ReleaseCalls));
        AssertState(rig, 1, 3, liveWorld: false, releasing: false);
        Assert.False(rig.Ledger.IsEmpty);

        var summary = rig.Tick(6000f, release: true); // long settled: the request begins the release at once
        Assert.NotNull(summary);
        Assert.Equal(3, summary.Released);
        Assert.Equal(5990f, summary.KeptSeconds);
        Assert.Equal(0f, summary.Seconds);
        Assert.Equal(tokens, rig.ReleaseOrder);
        Assert.True(rig.Ledger.IsEmpty);
    }

    [Fact]
    public void ARequestBeforeTheRaidSettledIsIgnoredAndARepeatedOneStartsOnTheSettleTick()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var token = Token("a");
        rig.Ledger.Add(world, token, RaidBundleHoldSource.SlotView);
        world.Gone = true;
        for (int i = 0; i < Settle - 1; i++)
        {
            Assert.Null(rig.Tick(1f + i, release: true));
            Assert.False(rig.Ledger.IsReleasing);
            Assert.Equal(0, token.ReleaseCalls);
        }

        var summary = rig.Tick(10f, release: true); // the settle tick
        Assert.NotNull(summary);
        Assert.Equal(1, token.ReleaseCalls);
        Assert.Equal(1, summary.Released);
    }

    [Fact]
    public void ARequestThatCameBeforeTheSettleTickIsNotRemembered()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var token = Token("a");
        rig.Ledger.Add(world, token, RaidBundleHoldSource.SlotView);
        world.Gone = true;
        Assert.Null(rig.Tick(1f, release: true)); // ignored: not settled
        for (int i = 0; i < 40; i++) Assert.Null(rig.Tick(2f + i, release: false));
        Assert.Equal(0, token.ReleaseCalls);
        AssertState(rig, 1, 1, liveWorld: false, releasing: false);
    }

    [Fact]
    public void RaidsAreReleasedOldestFirstOneRequestEach()
    {
        var rig = new Rig();
        var a = Tracked(rig, "a"); var b = Tracked(rig, "b"); var c = Tracked(rig, "c");
        var aTokens = Added(rig, a, "a", 2);
        var bTokens = Added(rig, b, "b", 2);
        var cTokens = Added(rig, c, "c", 2);
        a.Gone = true; b.Gone = true; c.Gone = true;
        for (int i = 0; i < Settle + 2; i++) Assert.Null(rig.Tick(1f + i, release: false));
        Assert.Empty(rig.ReleaseOrder);

        var first = rig.Tick(10f, release: true);
        Assert.NotNull(first);
        Assert.Equal(aTokens, rig.ReleaseOrder);
        AssertState(rig, 2, 4, liveWorld: false, releasing: false);
        for (int i = 0; i < 6; i++) Assert.Null(rig.Tick(11f + i, release: false));
        Assert.Equal(aTokens, rig.ReleaseOrder); // nothing without the next request

        Assert.NotNull(rig.Tick(20f, release: true));
        Assert.Equal(aTokens.Concat(bTokens), rig.ReleaseOrder);
        Assert.NotNull(rig.Tick(21f, release: true));
        Assert.Equal(aTokens.Concat(bTokens).Concat(cTokens), rig.ReleaseOrder);
        Assert.True(rig.Ledger.IsEmpty);
    }

    [Fact]
    public void ABegunReleaseGoesOnWithoutTheFlag()
    {
        int budget = RaidBundleHoldLedger<HoldWorld, HoldToken>.ReleasesPerTick;
        var rig = new Rig();
        var a = Tracked(rig, "a"); var b = Tracked(rig, "b");
        var aTokens = Costly(rig, a, "a", budget + 5, 1);
        var waiting = Token("waiting", finished: false);
        rig.Ledger.Add(a, waiting, RaidBundleHoldSource.SlotView);
        var bTokens = Added(rig, b, "b", 2);
        a.Gone = true; b.Gone = true;
        rig.TickToBeforeSettle(1f);

        Assert.Null(rig.Tick(1f, release: true));
        Assert.True(rig.Ledger.IsReleasing);
        Assert.Equal(budget, rig.ReleaseOrder.Count);
        Assert.Null(rig.Tick(2f, release: false)); // the other 5 follow without a request
        Assert.Equal(aTokens, rig.ReleaseOrder);
        for (int i = 0; i < 10; i++) Assert.Null(rig.Tick(3f + i, release: false)); // the unfinished token keeps it going
        Assert.True(rig.Ledger.IsReleasing);
        Assert.Equal(aTokens, rig.ReleaseOrder);

        waiting.Finished = true;
        var summary = rig.Tick(20f, release: false);
        Assert.NotNull(summary);
        Assert.Equal(budget + 6, summary.Released);
        Assert.False(rig.Ledger.IsReleasing);
        Assert.All(bTokens, t => Assert.Equal(0, t.ReleaseCalls)); // the second raid needs its own request
        AssertState(rig, 1, 2, liveWorld: false, releasing: false);
    }

    [Fact]
    public void ANewRequestOnlyStartsTheNextRaidOnceTheFirstIsDone()
    {
        var rig = new Rig();
        var a = Tracked(rig, "a"); var b = Tracked(rig, "b");
        var waiting = Token("waiting", finished: false);
        var aDone = Added(rig, a, "a", 1);
        rig.Ledger.Add(a, waiting, RaidBundleHoldSource.SlotView);
        var bTokens = Added(rig, b, "b", 2);
        a.Gone = true; b.Gone = true;
        rig.TickToBeforeSettle(1f);

        for (int i = 0; i < 20; i++) Assert.Null(rig.Tick(1f + i, release: true)); // asked on every call, a is still unfinished
        Assert.Equal(aDone, rig.ReleaseOrder);
        Assert.All(bTokens, t => Assert.Equal(0, t.ReleaseCalls));
        Assert.True(rig.Ledger.IsReleasing);

        waiting.Finished = true;
        var first = rig.Tick(30f, release: true); // a ends in this call; b is not begun in it
        Assert.NotNull(first);
        Assert.Equal(2, first.Released);
        Assert.All(bTokens, t => Assert.Equal(0, t.ReleaseCalls));
        AssertState(rig, 1, 2, liveWorld: false, releasing: false);

        Assert.Null(rig.Tick(31f, release: false)); // no request, no release
        Assert.All(bTokens, t => Assert.Equal(0, t.ReleaseCalls));
        var second = rig.Tick(32f, release: true);
        Assert.NotNull(second);
        Assert.Equal(2, second.Released);
        Assert.Equal(aDone.Append(waiting).Concat(bTokens), rig.ReleaseOrder);
    }

    [Fact]
    public void AtMostOneSummaryPerCallEvenWhenTwoEmptyRaidsAreSettled()
    {
        var rig = new Rig();
        var a = Tracked(rig, "a"); var b = Tracked(rig, "b");
        rig.Ledger.CountLoad(a, true);
        rig.Ledger.CountLoad(b, false);
        rig.Ledger.CountLoad(b, false);
        a.Gone = true; b.Gone = true;
        for (int i = 0; i < Settle - 1; i++) Assert.Null(rig.Tick(1f + i, release: false));

        var first = rig.Tick(10f, release: false); // both are settled and empty: a's summary alone
        Assert.NotNull(first);
        Assert.Equal(1, first.LoadsSeen);
        Assert.Equal(1, rig.Ledger.KeptRaids);
        var second = rig.Tick(11f, release: false);
        Assert.NotNull(second);
        Assert.Equal(2, second.LoadsSeen);
        Assert.True(rig.Ledger.IsEmpty);
    }

    [Fact]
    public void TheStateIsReadableInEveryPhase()
    {
        var rig = new Rig();
        AssertState(rig, 0, 0, liveWorld: false, releasing: false);
        var a = Tracked(rig, "a");
        AssertState(rig, 0, 0, liveWorld: true, releasing: false);
        var aTokens = Added(rig, a, "a", 3);
        var waiting = Token("waiting", finished: false);
        rig.Ledger.Add(a, waiting, RaidBundleHoldSource.SlotView);
        AssertState(rig, 0, 0, liveWorld: true, releasing: false);

        a.Gone = true; // not noticed yet
        AssertState(rig, 0, 0, liveWorld: true, releasing: false);
        Assert.Null(rig.Tick(1f, release: false)); // noticed
        AssertState(rig, 1, 4, liveWorld: false, releasing: false);

        var b = Tracked(rig, "b");
        var bTokens = Added(rig, b, "b", 2);
        AssertState(rig, 1, 4, liveWorld: true, releasing: false);
        Assert.Null(rig.Tick(2f, release: false));
        Assert.Null(rig.Tick(3f, release: true)); // the settle tick: a's release begins, its unfinished token stays
        AssertState(rig, 1, 1, liveWorld: true, releasing: true);
        Assert.Equal(aTokens, rig.ReleaseOrder);

        waiting.Finished = true;
        Assert.NotNull(rig.Tick(4f, release: false));
        AssertState(rig, 0, 0, liveWorld: true, releasing: false);

        b.Gone = true;
        Assert.Null(rig.Tick(5f, release: false));
        AssertState(rig, 1, 2, liveWorld: false, releasing: false);
        Assert.Null(rig.Tick(6f, release: false));
        Assert.NotNull(rig.Tick(7f, release: true));
        AssertState(rig, 0, 0, liveWorld: false, releasing: false);
        Assert.True(rig.Ledger.IsEmpty);
        Assert.Equal(bTokens, rig.ReleaseOrder.Skip(4));
    }

    [Fact]
    public void KeptSecondsRunFromTheWorldsEndToTheReleaseStartAndSecondsFromThereToTheLastHold()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var done = Token("done");
        var slow = Token("slow", finished: false);
        rig.Ledger.Add(world, done, RaidBundleHoldSource.SlotView);
        rig.Ledger.Add(world, slow, RaidBundleHoldSource.SlotView);
        world.Gone = true;
        rig.TickToBeforeSettle(10f); // the world is noticed gone at 10
        Assert.Null(rig.Tick(30f, release: false)); // settled, not asked
        Assert.Null(rig.Tick(30f, release: true));  // the release begins at 30; the slow token is 20 s past the world's end
        slow.Finished = true;
        var summary = rig.Tick(35f, release: false);
        Assert.NotNull(summary);
        Assert.Equal(20f, summary.KeptSeconds);
        Assert.Equal(5f, summary.Seconds);
        Assert.Equal(2, summary.Released);
    }

    [Fact]
    public void UnfinishedTokensOfALongKeptRaidAreAbandonedNotReleased()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var done = Token("done");
        var unfinished = Token("u", finished: false);
        rig.Ledger.Add(world, done, RaidBundleHoldSource.SlotView);
        rig.Ledger.Add(world, unfinished, RaidBundleHoldSource.SlotView);
        world.Gone = true;
        rig.TickToBeforeSettle(100f);
        Assert.Null(rig.Tick(100f, release: false));
        var summary = rig.Tick(100f + 1000f, release: true);
        Assert.NotNull(summary);
        Assert.Equal(1, summary.Released);
        Assert.Equal(1, summary.Abandoned);
        Assert.Equal(0, unfinished.ReleaseCalls);
        Assert.False(unfinished.Released);
        Assert.Equal(new[] { done }, rig.ReleaseOrder);
        Assert.Equal(1000f, summary.KeptSeconds);
        Assert.Equal(0f, summary.Seconds);
    }

    [Fact]
    public void TheUnfinishedLimitCountsFromTheWorldsEndNotFromTheReleaseStart()
    {
        float limit = RaidBundleHoldLedger<HoldWorld, HoldToken>.UnfinishedLimitSeconds;
        var rig = new Rig();
        var world = Tracked(rig);
        var unfinished = Token("u", finished: false);
        rig.Ledger.Add(world, unfinished, RaidBundleHoldSource.SlotView);
        world.Gone = true;
        rig.TickToBeforeSettle(100f);
        Assert.Null(rig.Tick(100f + limit - 5f, release: true)); // begins 5 s before the limit: still waiting
        Assert.True(rig.Ledger.IsReleasing);
        Assert.Null(rig.Tick(100f + limit - 0.5f, release: false));
        var summary = rig.Tick(100f + limit, release: false); // 60 s after the world's end, 5 s after the release began
        Assert.NotNull(summary);
        Assert.Equal(1, summary.Abandoned);
        Assert.Equal(limit - 5f, summary.KeptSeconds);
        Assert.Equal(5f, summary.Seconds);
    }

    [Fact]
    public void ALiveWorldIsNeverReleasedWhateverTheFlagSays()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var tokens = Added(rig, world, "t", 3);
        for (int i = 0; i < 300; i++) Assert.Null(rig.Tick(1f + i * 20f, release: true));
        Assert.Empty(rig.ReleaseOrder);
        Assert.Equal(3, rig.Ledger.HeldFor(world));
        AssertState(rig, 0, 0, liveWorld: true, releasing: false);

        world.Gone = true; // the world ends: only now, and only after the settle ticks
        for (int i = 0; i < Settle - 1; i++)
        {
            Assert.Null(rig.Tick(10000f + i, release: true));
            Assert.Empty(rig.ReleaseOrder);
        }

        Assert.NotNull(rig.Tick(10100f, release: true));
        Assert.Equal(tokens, rig.ReleaseOrder);
    }

    [Fact]
    public void ARaidKeptForAVeryLongTimeStillSettlesImmediatelyAndCountersDoNotWrap()
    {
        // The settle counter stops at SettleTicks, so neither the oldest raid nor the younger ones that only age can overflow it.
        var rig = new Rig();
        var a = Tracked(rig, "a"); var b = Tracked(rig, "b");
        var aTokens = Added(rig, a, "a", 1);
        var bTokens = Added(rig, b, "b", 1);
        a.Gone = true; b.Gone = true;
        for (int i = 0; i < 200_000; i++) rig.Ledger.Tick(i, releaseOldest: false, paused: false);
        Assert.Empty(rig.ReleaseOrder);
        AssertState(rig, 2, 2, liveWorld: false, releasing: false);

        var first = rig.Tick(200_000f, release: true);
        Assert.NotNull(first);
        Assert.Equal(aTokens, rig.ReleaseOrder);
        Assert.Equal(0f, first.Seconds);
        var second = rig.Tick(200_001f, release: true);
        Assert.NotNull(second);
        Assert.Equal(aTokens.Concat(bTokens), rig.ReleaseOrder);
        Assert.True(rig.Ledger.IsEmpty);
    }

    // ---- Paused: nothing is released, nothing begins; worlds are still seen gone ---------------------------------------

    [Fact]
    public void PausedBlocksTheStartOfAReleaseWhateverTheRequestSays()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var tokens = Added(rig, world, "t", 2);
        world.Gone = true;
        rig.TickToBeforeSettle(1f);
        for (int i = 0; i < 200; i++) Assert.Null(rig.Tick(2f + i, release: true, paused: true));
        Assert.Empty(rig.ReleaseOrder);
        Assert.All(tokens, t => Assert.Equal(0, t.ReleaseCalls));
        AssertState(rig, 1, 2, liveWorld: false, releasing: false);

        var summary = rig.Tick(300f, release: true, paused: false); // the pause ends: the request is taken at once
        Assert.NotNull(summary);
        Assert.Equal(2, summary.Released);
        Assert.Equal(tokens, rig.ReleaseOrder);
    }

    [Fact]
    public void PausedPausesABegunReleaseAndItGoesOnAfterwardsWithoutANewRequest()
    {
        int budget = RaidBundleHoldLedger<HoldWorld, HoldToken>.ReleasesPerTick;
        var rig = new Rig();
        var world = Tracked(rig);
        var tokens = Added(rig, world, "t", budget + 5);
        world.Gone = true;
        rig.TickToBeforeSettle(1f);
        Assert.Null(rig.Tick(1f, release: true));
        Assert.True(rig.Ledger.IsReleasing);
        Assert.Equal(budget, rig.ReleaseOrder.Count);

        for (int i = 0; i < 20; i++) Assert.Null(rig.Tick(2f + i, release: false, paused: true));
        Assert.Equal(budget, rig.ReleaseOrder.Count); // nothing moved while paused
        Assert.True(rig.Ledger.IsReleasing);
        AssertState(rig, 1, 5, liveWorld: false, releasing: true);

        var summary = rig.Tick(30f, release: false, paused: false); // no request, no new start: the begun release goes on
        Assert.NotNull(summary);
        Assert.Equal(budget + 5, summary.Released);
        Assert.Equal(tokens, rig.ReleaseOrder);
        Assert.All(tokens, t => Assert.Equal(1, t.ReleaseCalls));
        Assert.False(rig.Ledger.IsReleasing);
        Assert.True(rig.Ledger.IsEmpty);
    }

    [Fact]
    public void PausedStillMarksWorldsGoneAndSettlesThem()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        var tokens = Added(rig, world, "t", 2);
        AssertState(rig, 0, 0, liveWorld: true, releasing: false);
        world.Gone = true;
        Assert.Null(rig.Tick(10f, release: true, paused: true)); // noticed gone while paused
        AssertState(rig, 1, 2, liveWorld: false, releasing: false);
        Assert.Null(rig.Tick(11f, release: true, paused: true));
        Assert.Null(rig.Tick(12f, release: true, paused: true)); // settled by now
        Assert.Empty(rig.ReleaseOrder);

        var summary = rig.Tick(50f, release: true, paused: false); // the first unpaused call releases at once
        Assert.NotNull(summary);
        Assert.Equal(tokens, rig.ReleaseOrder);
        Assert.Equal(40f, summary.KeptSeconds); // counted from the call that saw the world gone, paused or not
        Assert.Equal(0f, summary.Seconds);
    }

    [Fact]
    public void ALiveWorldIsNotReleasedWhilePausedEither()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        Added(rig, world, "t", 2);
        for (int i = 0; i < 50; i++) Assert.Null(rig.Tick(1f + i, release: true, paused: true));
        Assert.Empty(rig.ReleaseOrder);
        AssertState(rig, 0, 0, liveWorld: true, releasing: false);
    }

    // ---- A raid that holds nothing is dropped at once, asked or not ------------------------------------------------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnEmptyGoneRaidIsDroppedOnItsSettleTickWithASummaryAndWithoutARequest(bool paused)
    {
        var rig = new Rig();
        var world = Tracked(rig);
        rig.Ledger.CountLoad(world, true);
        rig.Ledger.CountLoad(world, false);
        world.Gone = true;
        Assert.Null(rig.Tick(10f, release: false, paused: paused)); // noticed
        Assert.Null(rig.Tick(11f, release: false, paused: paused)); // not settled yet: not dropped
        Assert.False(rig.Ledger.IsEmpty);
        AssertState(rig, 1, 0, liveWorld: false, releasing: false);

        var summary = rig.Tick(25f, release: false, paused: paused); // the settle tick
        Assert.NotNull(summary);
        Assert.Equal(2, summary.LoadsSeen);
        Assert.Equal(1, summary.TokensSeen);
        Assert.Equal(0, summary.Captured);
        Assert.Equal(0, summary.Released);
        Assert.Equal(15f, summary.KeptSeconds);
        Assert.Equal(0f, summary.Seconds);
        Assert.True(rig.Ledger.IsEmpty);
        Assert.Empty(rig.ReleaseOrder);
        Assert.Null(rig.Tick(26f, release: true, paused: paused));
    }

    [Fact]
    public void AnEmptyRaidIsNotDroppedBeforeItSettled()
    {
        var rig = new Rig();
        var world = Tracked(rig);
        world.Gone = true;
        for (int i = 0; i < Settle - 1; i++)
        {
            Assert.Null(rig.Tick(1f + i, release: true));
            Assert.False(rig.Ledger.IsEmpty);
        }

        Assert.NotNull(rig.Tick(10f, release: true));
        Assert.True(rig.Ledger.IsEmpty);
    }

    [Fact]
    public void AnEmptyRaidThatIsNotTheOldestIsDroppedToo()
    {
        var rig = new Rig();
        var a = Tracked(rig, "a"); var b = Tracked(rig, "b");
        var aTokens = Added(rig, a, "a", 2);
        rig.Ledger.CountLoad(b, false);
        a.Gone = true; b.Gone = true;
        rig.TickToBeforeSettle(1f);
        var summary = rig.Tick(1f, release: false); // a is the oldest and is not asked for; b holds nothing
        Assert.NotNull(summary);
        Assert.Equal(1, summary.LoadsSeen);
        Assert.Equal(0, summary.Released);
        AssertState(rig, 1, 2, liveWorld: false, releasing: false);
        Assert.All(aTokens, t => Assert.Equal(0, t.ReleaseCalls));
    }

    [Fact]
    public void AnEmptyYoungerRaidIsDroppedWhileTheOlderOneWaitsPaused()
    {
        int budget = RaidBundleHoldLedger<HoldWorld, HoldToken>.ReleasesPerTick;
        var rig = new Rig();
        var a = Tracked(rig, "a"); var b = Tracked(rig, "b");
        Added(rig, a, "a", budget + 5);
        a.Gone = true; b.Gone = true;
        rig.TickToBeforeSettle(1f);
        var first = rig.Tick(1f, release: true, paused: true); // b is dropped, a waits
        Assert.NotNull(first);
        Assert.Empty(rig.ReleaseOrder);
        AssertState(rig, 1, budget + 5, liveWorld: false, releasing: false);
    }

    [Fact]
    public void OneSummaryPerCallWhenAnEmptyRaidAndAFinishedReleaseCoincide()
    {
        var rig = new Rig();
        var a = Tracked(rig, "a"); var b = Tracked(rig, "b");
        rig.Ledger.CountLoad(a, false);
        var bTokens = Added(rig, b, "b", 2);
        a.Gone = true; b.Gone = true;
        rig.TickToBeforeSettle(1f);
        var first = rig.Tick(1f, release: true); // a is empty and dropped; b's release does not begin in this call
        Assert.NotNull(first);
        Assert.Equal(1, first.LoadsSeen);
        Assert.Equal(0, first.Released);
        Assert.All(bTokens, t => Assert.Equal(0, t.ReleaseCalls));
        Assert.False(rig.Ledger.IsReleasing);
        AssertState(rig, 1, 2, liveWorld: false, releasing: false);

        var second = rig.Tick(2f, release: true);
        Assert.NotNull(second);
        Assert.Equal(2, second.Released);
        Assert.True(rig.Ledger.IsEmpty);
    }

    [Fact]
    public void ABegunReleaseDoesNotAdvanceInTheCallThatDropsAnEmptyRaid()
    {
        int budget = RaidBundleHoldLedger<HoldWorld, HoldToken>.ReleasesPerTick;
        var rig = new Rig();
        var empty = Tracked(rig, "empty"); // the older raid, still living while the other one is released
        var a = Tracked(rig, "a");
        var aTokens = Added(rig, a, "a", budget * 2 + 10);
        a.Gone = true;
        rig.TickToBeforeSettle(1f);
        Assert.Null(rig.Tick(1f, release: true));
        Assert.Equal(budget, rig.ReleaseOrder.Count);

        empty.Gone = true;
        Assert.Null(rig.Tick(2f, release: false, paused: true)); // noticed; a paused
        Assert.Null(rig.Tick(3f, release: false, paused: true));
        Assert.Equal(budget, rig.ReleaseOrder.Count);
        var summary = rig.Tick(4f, release: false); // the empty raid settles: dropped, and the release stays where it was
        Assert.NotNull(summary);
        Assert.Equal(0, summary.Released);
        Assert.Equal(budget, rig.ReleaseOrder.Count);
        Assert.True(rig.Ledger.IsReleasing);

        Assert.Null(rig.Tick(5f, release: false)); // the next call goes on with the release
        Assert.Equal(budget * 2, rig.ReleaseOrder.Count);
        Assert.Equal(aTokens.Take(budget * 2), rig.ReleaseOrder);
    }

    // ---- VisitHeld ---------------------------------------------------------------------------------------------------

    [Fact]
    public void VisitHeldSeesTheHoldsOfLivingAndOfKeptRaidsAndNoneOfAReleasedOne()
    {
        var rig = new Rig();
        var released = Tracked(rig, "released"); var kept = Tracked(rig, "kept"); var living = Tracked(rig, "living");
        var releasedTokens = Added(rig, released, "r", 2);
        var keptTokens = Added(rig, kept, "k", 2);
        var livingTokens = Added(rig, living, "l", 3);
        released.Gone = true;
        rig.TickToBeforeSettle(1f);
        Assert.NotNull(rig.Tick(1f, release: true)); // the first raid is released and gone from the ledger
        kept.Gone = true;
        Assert.Null(rig.Tick(2f, release: false)); // noticed, not asked for

        var seen = new List<HoldToken>();
        rig.Ledger.VisitHeld(seen.Add);
        Assert.Equal(keptTokens.Concat(livingTokens), seen);
        Assert.DoesNotContain(seen, t => releasedTokens.Contains(t));

        var none = new List<HoldToken>();
        new Rig().Ledger.VisitHeld(none.Add);
        Assert.Empty(none);
    }

    [Fact]
    public void TheConstructorRefusesNullDelegates()
    {
        Func<HoldWorld, bool> gone = _ => false;
        Func<HoldToken, bool> flag = _ => false;
        Action<HoldToken> release = _ => { };
        Assert.Throws<ArgumentNullException>(() => new RaidBundleHoldLedger<HoldWorld, HoldToken>(null!, flag, flag, release));
        Assert.Throws<ArgumentNullException>(() => new RaidBundleHoldLedger<HoldWorld, HoldToken>(gone, null!, flag, release));
        Assert.Throws<ArgumentNullException>(() => new RaidBundleHoldLedger<HoldWorld, HoldToken>(gone, flag, null!, release));
        Assert.Throws<ArgumentNullException>(() => new RaidBundleHoldLedger<HoldWorld, HoldToken>(gone, flag, flag, null!));
    }

    [Fact]
    public void TheLimitsHaveTheirContract()
    {
        // Pinned exactly: the harness (tools/RaidBundleReleaseChecks) and the native run's numbers assume these.
        Assert.Equal(3, RaidBundleHoldLedger<HoldWorld, HoldToken>.SettleTicks);
        Assert.Equal(32, RaidBundleHoldLedger<HoldWorld, HoldToken>.ReleasesPerTick);
        Assert.Equal(400, RaidBundleHoldLedger<HoldWorld, HoldToken>.CostPerTick);
        Assert.Equal(60f, RaidBundleHoldLedger<HoldWorld, HoldToken>.UnfinishedLimitSeconds);
    }
}
