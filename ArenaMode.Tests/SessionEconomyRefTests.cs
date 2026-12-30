using ArenaMode.Server.SessionEconomy;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;

namespace ArenaMode.Tests;

/// <summary>
/// Ref, whom the publishing step opens: he keeps his own stock and prices, and all of it can be bought.
/// </summary>
[Collection(ArenaContextSerialCollection.Name)]
public sealed class SessionEconomyRefTests : IDisposable
{
    private readonly SessionEconomyLoadStart _start = new();
    private static MongoId Owner => SessionEconomyLoadStart.Owner;
    private Trader Ref => _start.Table[Traders.REF];

    public void Dispose() => _start.Dispose();

    private IReadOnlyList<string> Warnings => SessionEconomyTestLogger.Lines(_start.PublishLogger, "Warning");

    private static IEnumerable<MongoId> Others(SessionEconomyLoadStart start) => start.Table.Keys.Where(id => id != Traders.REF);

    [Fact]
    public async Task EveryLoyaltyLevelAsksForNothing()
    {
        var levels = Ref.Base.LoyaltyLevels!.ToList();

        await _start.Load();

        Assert.Equal(levels.Count, Ref.Base.LoyaltyLevels!.Count);
        for (var index = 0; index < levels.Count; index++)
        {
            var level = Ref.Base.LoyaltyLevels[index];
            // The same objects, changed: whoever holds them sees the change, and nothing else of them is lost.
            Assert.Same(levels[index], level);
            Assert.Equal((1, 0L, -1000d), (level.MinLevel, level.MinSalesSum, level.MinStanding));
        }
        Assert.Empty(Warnings);
    }

    [Fact]
    public async Task ANegativeStandingStillGivesLevelFour()
    {
        Assert.Equal(1, _start.SptLoyaltyLevel(Traders.REF));
        _start.Entry(Owner, Traders.REF).Standing = -7;

        await _start.Load();

        Assert.Equal(4, _start.SptLoyaltyLevel(Traders.REF));
        Assert.Equal(1, _start.SptLoyaltyLevel(Traders.PRAPOR));
    }

    [Fact]
    public async Task HisStockPricesAndCoefficientsStay()
    {
        var assort = Ref.Assort;
        assort.Items.Add(new Item { Id = new MongoId("c00000000000000000000009"), Template = new MongoId("a00000000000000000000001"), ParentId = "hideout", SlotId = "hideout" });
        assort.LoyalLevelItems[assort.Items[0].Id] = 4;
        assort.BarterScheme[assort.Items[0].Id] = [[new BarterScheme { Count = 80, Template = new MongoId("5d235b4d86f7742e017bc88a") }]];
        var coefficients = Ref.Base.LoyaltyLevels!.Select(level => (level.BuyPriceCoefficient, level.InsurancePriceCoefficient)).ToList();

        await _start.Load();

        Assert.Same(assort, Ref.Assort);
        Assert.Single(assort.Items);
        Assert.Equal(4, assort.LoyalLevelItems[assort.Items[0].Id]);
        Assert.Equal(80, assort.BarterScheme[assort.Items[0].Id][0][0].Count);
        Assert.Equal(4711, assort.NextResupply);
        Assert.Equal(coefficients, Ref.Base.LoyaltyLevels!.Select(level => (level.BuyPriceCoefficient, level.InsurancePriceCoefficient)));
    }

    [Fact]
    public async Task HisQuestLocksAreGoneAndNobodyElsesAre()
    {
        var before = Others(_start).ToDictionary(id => id, _start.DescribeTrader);
        Assert.Equal(2, Ref.QuestAssort["success"].Count);

        await _start.Load();

        Assert.All(Ref.QuestAssort.Values, Assert.Empty);
        Assert.Equal(3, Ref.QuestAssort.Count);
        Assert.All(before, pair => Assert.Equal(pair.Value, _start.DescribeTrader(pair.Key)));
    }

    [Fact]
    public async Task HeIsUnlockedForTheLeasesProfileOnly()
    {
        var other = new MongoId("e00000000000000000000002");
        _start.Profiles[other] = SessionEconomyLoadStart.ProfileWithLockedTraders();

        await _start.Load();

        Assert.True(_start.Entry(Owner, Traders.REF).Unlocked);
        Assert.False(_start.Entry(other, Traders.REF).Unlocked);
    }

    [Fact]
    public async Task ARefWithoutQuestLocksIsOpenedToo()
    {
        _start.Table[Traders.REF] = new Trader { Base = Ref.Base, Assort = Ref.Assort, Dialogue = null!, QuestAssort = null! };

        await _start.Load();

        Assert.True(_start.Entry(Owner, Traders.REF).Unlocked);
        Assert.Equal(4, _start.SptLoyaltyLevel(Traders.REF));
        Assert.Empty(Warnings);
    }

    public static IEnumerable<object[]> Unusable()
    {
        object[] Case(string name, Action<SessionEconomyLoadStart> breakIt) => [name, breakIt];

        yield return Case("not in the server", s => s.Table.Remove(Traders.REF));
        yield return Case("no base", s => s.Table[Traders.REF] = new Trader
            { Base = null!, Assort = s.Table[Traders.REF].Assort, Dialogue = null!, QuestAssort = s.Table[Traders.REF].QuestAssort });
        yield return Case("no loyalty levels", s => s.Table[Traders.REF].Base.LoyaltyLevels = null);
        yield return Case("an empty loyalty level", s => s.Table[Traders.REF].Base.LoyaltyLevels![2] = null!);
        yield return Case("no entry in the profile", s => s.Profiles[Owner].CharacterData!.PmcData!.TradersInfo!.Remove(Traders.REF));
        // Jaeger is looked up first; only Ref's lookup fails.
        yield return Case("lookup throws", s =>
        {
            var lookups = 0;
            s.ProfileLookup = id => ++lookups == 1 ? s.Profiles[id] : throw new InvalidOperationException("saves broke");
        });
    }

    [Theory]
    [MemberData(nameof(Unusable))]
    public async Task ARefThatCannotBeOpenedStaysAsHeWasAndCostsNothingElse(string name, Action<SessionEconomyLoadStart> breakIt)
    {
        breakIt(_start);
        var before = _start.Table.ContainsKey(Traders.REF) ? _start.DescribeRef() : null;
        await _start.EmptyFence();

        var step = _start.Publish();

        Assert.True(step.IsCompletedSuccessfully, name);
        if (before is not null)
            Assert.Equal(before, _start.DescribeRef());
        Assert.StartsWith("[ArenaMode] Ref stays as he was", Assert.Single(Warnings));
        Assert.True(_start.JaegerUnlocked(Owner));
        Assert.Equal(ArenaShopsOutcome.Active, ArenaSessionEconomyOutcome.Shops);
        Assert.Same(_start.Built.Assorts[ArenaShopTraders.All[0]], _start.Table[ArenaShopTraders.All[0]].Assort);
        Assert.Equal(0, _start.Regenerated);
        Assert.Single(SessionEconomyTestLogger.Lines(_start.PublishLogger, "Info"));
    }
}
