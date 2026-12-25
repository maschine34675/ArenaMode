using ArenaMode.Server.SessionEconomy;

namespace ArenaMode.Tests;

/// <summary>
/// The session economy's gate against a folder that owns nothing: a marker is not an ownership, and a failure
/// while asking is a no. The yes side needs a really acquired lease and sits with the fixture that makes one
/// (RewardOfflineSessionTests.SessionEconomy.cs).
/// </summary>
public sealed class SessionEconomyGateTests
{
    [Fact]
    public void ALoneMarkerWithAnOfflineSessionIdDoesNotOpenTheGate()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ArenaMode.SessionEconomyGate", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            // Everything a marker can claim, and no lease: nothing was acquired, so there is no private session.
            File.WriteAllText(Path.Combine(folder, "arena-session.json"),
                "{\"schema\":1,\"offlineSessionId\":\"0123456789abcdef0123456789abcdef\",\"profileId\":\"0123456789abcdef01234567\"}");
            var logger = SessionEconomyTestLogger.Create<ArenaPrivateSessionGate>();

            var gate = new ArenaPrivateSessionGate(logger) { Root = () => folder };

            Assert.Null(gate.OwnedProfile());
            Assert.Empty(SessionEconomyTestLogger.Lines(logger, "Warning"));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void AFailureWhileAskingIsANoWithOneWarning()
    {
        var logger = SessionEconomyTestLogger.Create<ArenaPrivateSessionGate>();
        var gate = new ArenaPrivateSessionGate(logger) { Root = () => throw new UnauthorizedAccessException("denied") };

        Assert.Null(gate.OwnedProfile());
        Assert.Null(gate.OwnedProfile());

        var warning = Assert.Single(SessionEconomyTestLogger.Lines(logger, "Warning"));
        Assert.StartsWith("[ArenaMode] ", warning, StringComparison.Ordinal);
        Assert.Contains("UnauthorizedAccessException", warning, StringComparison.Ordinal);
    }
}
