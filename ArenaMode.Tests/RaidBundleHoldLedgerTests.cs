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

        public RaidBundleHoldSummary Tick(float now) => Ledger.Tick(now, token =>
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
        for (int i = 0; i < RaidBundleHoldLedger<HoldWorld, HoldToken>.SettleTicks; i++) rig.Ledger.Tick(1f);
        Assert.Equal(1, token.ReleaseCalls);
    }

    private static List<HoldToken> Costly(Rig rig, HoldWorld world, string prefix, int count, int cost, bool finished = true)
    {
        var tokens = Enumerable.Range(0, count).Select(i => new HoldToken { Name = prefix + i, Cost = cost, Finished = finished }).ToList();
        foreach (var t in tokens) Assert.True(rig.Ledger.Add(world, t, RaidBundleHoldSource.SlotView));
        return tokens;
    }

    [Fact]
    public void TwoGoneRaidsShareOneReleaseBudgetPerTick()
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
        var first = rig.Tick(2f);
        Assert.NotNull(first);
        Assert.Equal(budget + 8, first.Released);
        Assert.Equal(budget + 8, rig.ReleaseOrder.Count);
        Assert.Null(rig.Tick(3f));
        Assert.Equal(budget + 8 + budget, rig.ReleaseOrder.Count);
        var second = rig.Tick(4f);
        Assert.NotNull(second);
        Assert.Equal(aTokens.Concat(bTokens), rig.ReleaseOrder);
        Assert.All(aTokens.Concat(bTokens), t => Assert.Equal(1, t.ReleaseCalls));
    }

    [Fact]
    public void TwoGoneRaidsShareOneCostBudgetPerTick()
    {
        var rig = new Rig(withCost: true);
        var a = Tracked(rig, "a");
        var b = Tracked(rig, "b");
        var aTokens = Costly(rig, a, "a", 2, 150);
        var aWaiting = Costly(rig, a, "w", 1, 150, finished: false)[0]; // keeps the first raid's list (and the loop) going
        var bTokens = Costly(rig, b, "b", 3, 150);
        a.Gone = true; b.Gone = true;
        rig.TickToBeforeSettle(1f);

        Assert.Null(rig.Tick(1f));
        // 400 - 150 - 150 = 100 is left for the second raid: one more token may pass it, then the call is out of budget.
        Assert.Equal(new[] { aTokens[0], aTokens[1], bTokens[0] }, rig.ReleaseOrder);
        var second = rig.Tick(2f); // the second raid is done now, the first still waits for its unfinished token
        Assert.NotNull(second);
        Assert.Equal(3, second.Released);
        Assert.Equal(new[] { aTokens[0], aTokens[1], bTokens[0], bTokens[1], bTokens[2] }, rig.ReleaseOrder);
        Assert.Equal(0, aWaiting.ReleaseCalls);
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
