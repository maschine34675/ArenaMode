using System.Text.Json;
using ArenaMode.Server;
using ArenaMode.Server.Routers;
using ArenaMode.Server.SessionEconomy;
using ArenaMode.Server.Services;
using ArenaMode.Shared;

namespace ArenaMode.Tests;

/// <summary>
/// The ping's <c>sessionEconomy</c> member: what the load steps recorded, and nothing else. The exact member sets of
/// a normal server and of an Arena instance are pinned in <see cref="ArenaServerInstanceTests"/>, which run
/// without any recorded outcome.
/// </summary>
[Collection(ArenaContextSerialCollection.Name)]
public sealed class SessionEconomyPingTests : IDisposable
{
    private readonly string _noMarkerDirectory = Directory.CreateTempSubdirectory("arena-ping-").FullName;
    private readonly ArenaShopsOutcome _oldShops = ArenaSessionEconomyOutcome.Shops;
    private readonly ArenaModeConfig _oldConfig = ArenaContext.Config;

    public SessionEconomyPingTests()
    {
        ArenaServerInstance.Initialize([], _noMarkerDirectory);
        ArenaSessionEconomyOutcome.Shops = ArenaShopsOutcome.Nothing;
    }

    public void Dispose()
    {
        ArenaSessionEconomyOutcome.Shops = _oldShops;
        ArenaContext.Config = _oldConfig;
        Directory.Delete(_noMarkerDirectory, recursive: true);
    }

    private static string Ping() => JsonSerializer.Serialize(ArenaModeRouter.BuildPing(null, default));

    [Fact]
    public void ASwitchThatIsOnWithoutAnOutcomeAddsNothing()
    {
        ArenaContext.Config = new ArenaModeConfig { SessionEconomy = new() { ArenaShops = true } };

        using var ping = JsonDocument.Parse(Ping());

        Assert.False(ping.RootElement.TryGetProperty(Protocol.SessionEconomyField, out _));
    }

    [Theory]
    [InlineData(true, "{\"arenaShops\":\"active\"}")]
    [InlineData(false, "{\"arenaShops\":\"failed\"}")]
    public void AnOutcomeIsAppendedAfterTheMembersEveryPingHas(bool published, string member)
    {
        // The switch is off here: the member reports what happened, whatever the file says now.
        ArenaContext.Config = new ArenaModeConfig();
        string without = Ping();
        ArenaSessionEconomyOutcome.Shops = published ? ArenaShopsOutcome.Active : ArenaShopsOutcome.Failed;

        Assert.Equal(without[..^1] + ",\"sessionEconomy\":" + member + "}", Ping());
    }
}
