using ArenaMode.Server.SessionEconomy;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;

namespace ArenaMode.Tests;

/// <summary>Jaeger's unlock, one of the session economy's two writes to the (private) profile.</summary>
[Collection(ArenaContextSerialCollection.Name)]
public sealed class SessionEconomyJaegerTests : IDisposable
{
    private readonly SessionEconomyLoadStart _start = new();
    private static MongoId Owner => SessionEconomyLoadStart.Owner;

    public void Dispose() => _start.Dispose();

    // Jaeger's only: without a usable profile Ref, whose tests are SessionEconomyRefTests, warns as well.
    private IReadOnlyList<string> Warnings => SessionEconomyTestLogger.Lines(_start.PublishLogger, "Warning")
        .Where(line => line.Contains("Jaeger", StringComparison.Ordinal)).ToList();

    [Fact]
    public async Task PublishingUnlocksJaegerForTheLeasesProfileOnly()
    {
        var other = new MongoId("e00000000000000000000002");
        _start.Profiles[other] = SessionEconomyLoadStart.ProfileWithLockedTraders();

        await _start.Load();

        Assert.True(_start.JaegerUnlocked(Owner));
        Assert.False(_start.JaegerUnlocked(other));
        Assert.Empty(Warnings);
    }

    public static IEnumerable<object[]> Unusable()
    {
        object[] Case(string name, Action<SessionEconomyLoadStart> breakIt) => [name, breakIt];

        yield return Case("not loaded", s => s.Profiles.Clear());
        yield return Case("no PMC", s => s.Profiles[Owner].CharacterData = new());
        yield return Case("no Jaeger entry", s => s.Profiles[Owner].CharacterData!.PmcData!.TradersInfo!.Remove(Traders.JAEGER));
        yield return Case("lookup throws", s => s.ProfileLookup = _ => throw new InvalidOperationException("saves broke"));
    }

    [Theory]
    [MemberData(nameof(Unusable))]
    public async Task AProfileWithoutJaegerKeepsTheShopsAndIsOneWarning(string name, Action<SessionEconomyLoadStart> breakIt)
    {
        breakIt(_start);
        await _start.EmptyFence();

        var step = _start.Publish();

        Assert.True(step.IsCompletedSuccessfully, name);
        AssertShopsStayed();
        Assert.StartsWith("[ArenaMode] Jaeger stays locked", Assert.Single(Warnings));
    }

    [Fact]
    public async Task AnInvalidProfileIsNotWrittenTo()
    {
        var info = _start.Profiles[Owner].ProfileInfo!;
        info.GetType().GetProperty("InvalidOrUnloadableProfile")!.SetValue(info, true); // only SPT can set it

        await _start.Load();

        Assert.False(_start.JaegerUnlocked(Owner));
        AssertShopsStayed();
        Assert.Single(Warnings);
    }

    private void AssertShopsStayed()
    {
        Assert.Equal(ArenaShopsOutcome.Active, ArenaSessionEconomyOutcome.Shops);
        Assert.Same(_start.Built.Assorts[ArenaShopTraders.All[0]], _start.Table[ArenaShopTraders.All[0]].Assort);
        Assert.Equal(0, _start.Regenerated);
        Assert.Single(SessionEconomyTestLogger.Lines(_start.PublishLogger, "Info"));
    }
}
