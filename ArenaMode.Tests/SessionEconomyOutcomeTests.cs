using System.Text.Json;
using ArenaMode.Server.SessionEconomy;
using ArenaMode.Shared;

namespace ArenaMode.Tests;

/// <summary>What the load steps report and what the ping would carry for it.</summary>
[Collection(ArenaContextSerialCollection.Name)]
public sealed class SessionEconomyOutcomeTests
{
    [Fact]
    public void EachOutcomeHasItsPingValueAndNothingHasNone()
    {
        var before = ArenaSessionEconomyOutcome.Shops;
        try
        {
            ArenaSessionEconomyOutcome.Shops = ArenaShopsOutcome.Nothing;
            Assert.Null(ArenaSessionEconomyOutcome.PingValue());

            ArenaSessionEconomyOutcome.Shops = ArenaShopsOutcome.Active;
            Assert.Equal("{\"arenaShops\":\"active\"}", JsonSerializer.Serialize(ArenaSessionEconomyOutcome.PingValue()));

            ArenaSessionEconomyOutcome.Shops = ArenaShopsOutcome.Failed;
            Assert.Equal("{\"arenaShops\":\"failed\"}", JsonSerializer.Serialize(ArenaSessionEconomyOutcome.PingValue()));
        }
        finally { ArenaSessionEconomyOutcome.Shops = before; }
    }

    [Fact]
    public void TheWireNamesAreTheAgreedOnes()
    {
        Assert.Equal("sessionEconomy", Protocol.SessionEconomyField);
        Assert.Equal("arenaShops", Protocol.ArenaShopsField);
        Assert.Equal("active", Protocol.ArenaShopsActive);
        Assert.Equal("failed", Protocol.ArenaShopsFailed);
    }
}
