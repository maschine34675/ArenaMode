using ArenaMode.Server.Rewards;
using ArenaMode.Server.SessionEconomy;
using SPTarkov.Server.Core.Models.Common;

namespace ArenaMode.Tests;

public sealed partial class RewardOfflineSessionTests
{
    /// <summary>
    /// The session economy's gate against a really acquired ownership: it names the lease's profile for the
    /// private tree only, and says no again once the ownership is released, although the marker stays.
    /// </summary>
    [Fact]
    public void SessionEconomyGateNamesTheOwnedProfileOfThePrivateTreeOnly()
    {
        using var f = new Fixture();
        f.Copy();
        var logger = SessionEconomyTestLogger.Create<ArenaPrivateSessionGate>();
        var inPrivate = new ArenaPrivateSessionGate(logger) { Root = () => f.Private + Path.DirectorySeparatorChar };
        var inNormal = new ArenaPrivateSessionGate(logger) { Root = () => f.Root };

        // The private tree with its lease and marker on disk, but nothing acquired yet.
        Assert.Null(inPrivate.OwnedProfile());

        f.Owner = RewardOfflineSession.StartPrivate(f.Private, f.Process);

        Assert.Equal(new MongoId(Fixture.Id), inPrivate.OwnedProfile());
        Assert.Null(inNormal.OwnedProfile());

        f.StopAndRecover();

        Assert.True(File.Exists(Path.Combine(f.Private, "arena-session.json")));
        Assert.Null(inPrivate.OwnedProfile());
        Assert.Empty(SessionEconomyTestLogger.Lines(logger, "Warning"));
    }
}
