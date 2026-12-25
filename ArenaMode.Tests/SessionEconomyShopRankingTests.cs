using ArenaMode.Server.SessionEconomy;

namespace ArenaMode.Tests;

/// <summary>The price rule and the tiers of the Arena shops, as numbers.</summary>
public sealed class SessionEconomyShopRankingTests
{
    private static ArenaShopRankKey Item(string template, double value, string group = "g", string pool = "p")
        => new(template, group, pool, ArenaShopRankKind.Item, value);

    private static ArenaShopRankKey Plate(string template, int armorClass, double price)
        => new(template, "plates", "gear", ArenaShopRankKind.Plate, price, armorClass);

    /// <summary>Items a, b, c... of one group, worth 10, 20, 30...</summary>
    private static List<ArenaShopRankKey> Group(int count, string group = "g", string pool = "p")
        => Enumerable.Range(0, count).Select(i => Item($"{group}{i:00}", 10 * (i + 1), group, pool)).ToList();

    private static int[] TiersInOrder(IReadOnlyCollection<ArenaShopRankKey> offers)
    {
        var tiers = ArenaShopRanking.Assign(offers);
        return offers.OrderBy(o => o.Template, StringComparer.Ordinal).Select(o => tiers[o.Template]).ToArray();
    }

    [Theory]
    [InlineData(2, new[] { 0, 5 })]
    [InlineData(3, new[] { 0, 3, 5 })]
    [InlineData(5, new[] { 0, 1, 3, 4, 5 })]
    [InlineData(6, new[] { 0, 1, 2, 3, 4, 5 })]
    [InlineData(7, new[] { 0, 0, 1, 2, 3, 4, 5 })]
    [InlineData(12, new[] { 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5 })]
    public void AGroupSpreadsFromTheFirstTraderToTheLast(int count, int[] tiers)
        => Assert.Equal(tiers, TiersInOrder(Group(count)));

    [Theory]
    [InlineData(5d, 0)]    // weakest of its pool
    [InlineData(35d, 2)]   // rank 3 of 7
    [InlineData(1000d, 5)] // strongest
    public void AnItemAloneInItsGroupRanksAmongItsWholePool(double value, int tier)
    {
        var offers = Group(6);
        offers.Add(Item("lone", value, "alone"));
        // Another pool with stronger items: it must not push the lone item down.
        offers.AddRange(Group(6, "other", "q").Select(o => o with { Value = o.Value * 1000 }));

        Assert.Equal(tier, ArenaShopRanking.Assign(offers)["lone"]);
    }

    [Fact]
    public void AnItemAloneInItsPoolGoesToTheFirstTrader()
        => Assert.Equal(0, ArenaShopRanking.Assign([Item("only", 1e9)])["only"]);

    [Fact]
    public void EqualValuesRankByTemplateIdWhateverTheOrderOfArrival()
    {
        var offers = Group(6).Select(o => o with { Value = 100 }).ToList();
        var shuffled = new List<ArenaShopRankKey> { offers[3], offers[5], offers[0], offers[4], offers[1], offers[2] };

        foreach (var order in new[] { offers, shuffled, offers.AsEnumerable().Reverse().ToList() })
            Assert.Equal([0, 1, 2, 3, 4, 5], TiersInOrder(order));
    }

    [Fact]
    public void PlatesOfClassSixGoToTheLastTraderAndTheRestOverTheSecondToTheFifth()
    {
        // Named so that neither the id nor the price alone gives the class order.
        var offers = new List<ArenaShopRankKey>
        {
            Plate("a-class6", 6, 1), Plate("b-class7", 7, 1),
            Plate("c", 3, 900), Plate("d", 3, 950), Plate("e", 4, 10), Plate("f", 4, 20),
            Plate("g", 5, 1), Plate("h", 5, 2), Plate("i", 5, 3), Plate("j", 5, 4),
        };

        var tiers = ArenaShopRanking.Assign(offers);

        Assert.Equal(5, tiers["a-class6"]);
        Assert.Equal(5, tiers["b-class7"]);
        Assert.Equal([1, 1, 2, 2, 3, 3, 4, 4], "cdefghij".Select(c => tiers[c.ToString()]).ToArray());
    }

    [Fact]
    public void ASingleLesserPlateIsNotSoldByTheFirstTrader()
        => Assert.Equal(1, ArenaShopRanking.Assign([Plate("p", 3, 10)])["p"]);

    [Theory]
    [InlineData(null)]
    [InlineData(0d)]
    [InlineData(-1d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void AnUnusablePriceAddsNothingAndRanksBelowEveryPricedItem(double? price)
    {
        Assert.Equal(0d, ArenaShopRanking.Price([price]));
        Assert.Equal(150d, ArenaShopRanking.Price([price, 100d, price, 50d]));

        var offers = new[] { Item("a-priced", ArenaShopRanking.Price([0.01])), Item("z-unpriced", ArenaShopRanking.Price([price])) };
        var tiers = ArenaShopRanking.Assign(offers);

        Assert.Equal(0, tiers["z-unpriced"]);
        Assert.Equal(5, tiers["a-priced"]);
    }

    [Fact]
    public void ABundleIsUnpricedOnlyWhenEveryPartIs()
    {
        Assert.Equal(0d, ArenaShopRanking.Price([null, 0d, double.NaN]));
        Assert.Equal(0d, ArenaShopRanking.Price([]));
        Assert.Equal(7d, ArenaShopRanking.Price([null, 7d]));
    }
}
