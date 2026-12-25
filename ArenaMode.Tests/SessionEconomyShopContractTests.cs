using ArenaMode.Server.SessionEconomy;
using SPTarkov.Server.Core.Models.Enums;

namespace ArenaMode.Tests;

/// <summary>The trader list the shop builder and the publishing step share.</summary>
public sealed class SessionEconomyShopContractTests
{
    [Fact]
    public void SevenShopsInTheAgreedTierOrder()
    {
        Assert.Equal(
            [Traders.PRAPOR, Traders.SKIER, Traders.PEACEKEEPER, Traders.MECHANIC, Traders.RAGMAN, Traders.JAEGER],
            ArenaShopTraders.Tiers);
        Assert.Equal(Traders.THERAPIST, ArenaShopTraders.Therapist);
        Assert.Equal(7, ArenaShopTraders.All.Distinct().Count());
        Assert.Equal(ArenaShopTraders.Tiers.Append(Traders.THERAPIST), ArenaShopTraders.All);
        Assert.DoesNotContain(Traders.FENCE, ArenaShopTraders.All);
        Assert.DoesNotContain(Traders.REF, ArenaShopTraders.All);
    }
}
