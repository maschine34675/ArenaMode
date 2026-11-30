using ArenaMode.Server.Routers;
using ArenaMode.Server.Services;
using ArenaMode.Shared;
using SPTarkov.Server.Core.Models.Common;
using Logger = ArenaMode.Tests.PitFireTeamPersistenceGuardTests.NoOpLogger;

namespace ArenaMode.Tests;

/// <summary>
/// The server's read-only answer to "how long does PitFireTeam's post-raid window still run for me":
/// the additive <c>postRaidSettleMs</c> member of the ping (docs/reviews/PFT-SETTLE-WAIT-20261130.md).
/// The window itself and the raid-start refusal built on it are not changed by it, and the tests
/// below pin that too.
/// </summary>
[Collection(ArenaContextSerialCollection.Name)]
public class PostRaidSettleRemainingTests
{
    private static readonly MongoId Session = new("0123456789abcdef01234567");
    private static readonly MongoId Other = new("89abcdef0123456701234567");
    private const string Token = "abababababababababababababababab";

    private sealed class Clock
    {
        public DateTime Now = new(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);
    }

    private static ArenaSessionService NewSessions(Clock clock, bool pftInstalled = true)
        => new(Logger.Create<ArenaSessionService>(), new PitFireTeamPersistenceGuard(() => clock.Now), () => pftInstalled);

    /// <summary>Arm, start and bind an Arena raid; returns the native end identity.</summary>
    private static string StartRaid(ArenaSessionService sessions)
    {
        Assert.True(sessions.BeginArmPreparation(Session, "factory4_day", "deathmatch", false, Token,
            deathmatchHostility: DeathmatchSelection.FreeForAll));
        Assert.True(sessions.CompleteArmPreparation(Session));
        string start = Protocol.BuildNativeStartIdentity(Token);
        Assert.Equal(ArenaLocalRaidStartDisposition.ArenaStarted,
            sessions.ProcessLocalRaidStart(Session, "factory4_day", start));
        Assert.True(sessions.BindNativeEndIdentity(Session, start, "factory4_day.Pmc unit-test", out var end));
        return end!;
    }

    private static void EndRaid(ArenaSessionService sessions, string end)
    {
        Assert.True(sessions.BeginNativeEndFinalization(Session, end));
        Assert.True(sessions.CompleteNativeEndFinalization(Session, end));
    }

    [Fact]
    public void IdleSessionInsideTheWindowReportsTheRemainingTimeAndTheWindowIsStillThirtySeconds()
    {
        var clock = new Clock();
        var sessions = NewSessions(clock);
        EndRaid(sessions, StartRaid(sessions));

        Assert.Equal(TimeSpan.FromSeconds(30), PitFireTeamPersistenceGuard.PostRaidFinalizationWindow);
        Assert.Equal(PitFireTeamPersistenceGuard.PostRaidFinalizationWindow, sessions.GetPostRaidSettleRemaining(Session));
        Assert.Equal(30000, ArenaModeRouter.PostRaidSettleMs(sessions, Session));

        clock.Now += TimeSpan.FromSeconds(15);
        Assert.Equal(TimeSpan.FromSeconds(15), sessions.GetPostRaidSettleRemaining(Session));
        Assert.Equal(15000, ArenaModeRouter.PostRaidSettleMs(sessions, Session));
    }

    [Fact]
    public void TheProtectionItselfIsUnchangedAndAgreesWithTheReportedTime()
    {
        var clock = new Clock();
        var sessions = NewSessions(clock);
        EndRaid(sessions, StartRaid(sessions));

        // Whenever a remaining time is reported the server refuses to arm (IsExternalProfileWriteProtected is
        // what HandleRaidStartLocked asks), and the moment the time is gone the refusal is gone with it.
        for (int second = 0; second < 30; second++)
        {
            Assert.NotNull(sessions.GetPostRaidSettleRemaining(Session));
            Assert.True(sessions.IsExternalProfileWriteProtected(Session));
            clock.Now += TimeSpan.FromSeconds(1);
        }

        Assert.Null(sessions.GetPostRaidSettleRemaining(Session));
        Assert.False(sessions.IsExternalProfileWriteProtected(Session));
    }

    [Fact]
    public void ClockEdgesAroundTheExpiryAreExactAndRoundUp()
    {
        var clock = new Clock();
        var sessions = NewSessions(clock);
        EndRaid(sessions, StartRaid(sessions));

        clock.Now += PitFireTeamPersistenceGuard.PostRaidFinalizationWindow - TimeSpan.FromMilliseconds(1);
        Assert.Equal(TimeSpan.FromMilliseconds(1), sessions.GetPostRaidSettleRemaining(Session));
        Assert.Equal(1, ArenaModeRouter.PostRaidSettleMs(sessions, Session));
        Assert.True(sessions.IsExternalProfileWriteProtected(Session));

        // A sub-millisecond remainder rounds UP: a reported 0 would read as "nothing to wait for".
        clock.Now += TimeSpan.FromTicks(TimeSpan.TicksPerMillisecond - 1);
        Assert.Equal(1, ArenaModeRouter.PostRaidSettleMs(sessions, Session));

        clock.Now += TimeSpan.FromTicks(1);
        Assert.Null(sessions.GetPostRaidSettleRemaining(Session));
        Assert.Null(ArenaModeRouter.PostRaidSettleMs(sessions, Session));
        Assert.False(sessions.IsExternalProfileWriteProtected(Session));

        clock.Now += TimeSpan.FromHours(1);
        Assert.Null(sessions.GetPostRaidSettleRemaining(Session));
    }

    [Fact]
    public void IdleSessionWithoutAWindowReportsNothing()
    {
        var clock = new Clock();
        var sessions = NewSessions(clock);
        Assert.Null(sessions.GetPostRaidSettleRemaining(Session));

        // PitFireTeam absent: the raid end opens no window at all.
        var absent = NewSessions(clock, pftInstalled: false);
        absent.Arm(Session, "factory4_day", "deathmatch", armToken: Token,
            deathmatchHostility: DeathmatchSelection.FreeForAll);
        absent.MarkIdle(Session);
        Assert.Null(absent.GetPostRaidSettleRemaining(Session));
        Assert.False(absent.BeginPostRaidFinalization(Session));
        Assert.Null(absent.GetPostRaidSettleRemaining(Session));

        // Armed and then cancelled back to Idle: the guard is cleared, there is no countdown.
        Assert.True(sessions.BeginArmPreparation(Session, "factory4_day", "deathmatch", false, Token,
            deathmatchHostility: DeathmatchSelection.FreeForAll));
        sessions.CancelArmPreparation(Session);
        Assert.Null(sessions.GetPostRaidSettleRemaining(Session));
    }

    [Fact]
    public void ASessionThatIsNotIdleNeverReportsACountdownEvenThoughItsGuardWindowIsRefreshed()
    {
        var clock = new Clock();
        var sessions = NewSessions(clock);

        Assert.True(sessions.BeginArmPreparation(Session, "factory4_day", "deathmatch", false, Token,
            deathmatchHostility: DeathmatchSelection.FreeForAll));
        Assert.True(sessions.IsExternalProfileWriteProtected(Session));
        Assert.Null(sessions.GetPostRaidSettleRemaining(Session));
        Assert.True(sessions.CompleteArmPreparation(Session));
        Assert.Null(sessions.GetPostRaidSettleRemaining(Session));

        string start = Protocol.BuildNativeStartIdentity(Token);
        Assert.Equal(ArenaLocalRaidStartDisposition.ArenaStarted,
            sessions.ProcessLocalRaidStart(Session, "factory4_day", start));
        Assert.True(sessions.BindNativeEndIdentity(Session, start, "factory4_day.Pmc unit-test", out var end));

        // The refresh on every access (the 5-minute boundary refresh of a live session) must stay invisible.
        for (int i = 0; i < 3; i++)
        {
            clock.Now += TimeSpan.FromMinutes(5);
            Assert.True(sessions.IsExternalProfileWriteProtected(Session));
            Assert.Null(sessions.GetPostRaidSettleRemaining(Session));
            Assert.Null(ArenaModeRouter.PostRaidSettleMs(sessions, Session));
        }

        Assert.True(sessions.BeginNativeEndFinalization(Session, end!));
        Assert.Null(sessions.GetPostRaidSettleRemaining(Session));
        Assert.True(sessions.CompleteNativeEndFinalization(Session, end!));
        Assert.NotNull(sessions.GetPostRaidSettleRemaining(Session));
    }

    [Fact]
    public void AnArmedWindowReplacingThePostRaidWindowIsNotAWaitOffer()
    {
        // The guard keeps one window per session; only BeginPostRaidFinalization may mark it as the
        // post-raid kind. A later armed/raid window over it must lose the mark.
        var clock = new Clock();
        var guard = new PitFireTeamPersistenceGuard(() => clock.Now);
        string id = Session.ToString();
        guard.BeginPostRaidFinalization(id);
        Assert.NotNull(guard.PostRaidFinalizationRemaining(id));
        guard.BeginArmed(id, TimeSpan.FromMinutes(5));
        Assert.True(guard.IsProtected(id));
        Assert.Null(guard.PostRaidFinalizationRemaining(id));
        guard.BeginRaid(id, TimeSpan.FromMinutes(5));
        Assert.Null(guard.PostRaidFinalizationRemaining(id));
        guard.BeginPostRaidFinalization(id);
        Assert.NotNull(guard.PostRaidFinalizationRemaining(id));
        guard.Clear(id);
        Assert.Null(guard.PostRaidFinalizationRemaining(id));
    }

    [Fact]
    public void AnotherSessionAndAnUnknownSessionSeeNothing()
    {
        var clock = new Clock();
        var sessions = NewSessions(clock);
        EndRaid(sessions, StartRaid(sessions));

        Assert.NotNull(sessions.GetPostRaidSettleRemaining(Session));
        Assert.Null(sessions.GetPostRaidSettleRemaining(Other));
        Assert.Null(ArenaModeRouter.PostRaidSettleMs(sessions, Other));
        Assert.Null(ArenaModeRouter.PostRaidSettleMs(null, Session));
    }

    [Fact]
    public void QueryingIsReadOnlyAndNeverShortensTheWindow()
    {
        var clock = new Clock();
        var sessions = NewSessions(clock);
        EndRaid(sessions, StartRaid(sessions));

        for (int i = 0; i < 50; i++)
            Assert.NotNull(sessions.GetPostRaidSettleRemaining(Session));
        Assert.Equal(PitFireTeamPersistenceGuard.PostRaidFinalizationWindow, sessions.GetPostRaidSettleRemaining(Session));
        Assert.True(sessions.IsExternalProfileWriteProtected(Session));
    }

    [Fact]
    public void ThePingCarriesTheMemberOnlyInsideTheWindowAndStaysOtherwiseUnchanged()
    {
        var clock = new Clock();
        var sessions = NewSessions(clock);

        var before = ArenaModeRouter.BuildPing(sessions, Session);
        Assert.False(before.ContainsKey(Protocol.PostRaidSettleField));

        EndRaid(sessions, StartRaid(sessions));
        clock.Now += TimeSpan.FromSeconds(12);
        var inside = ArenaModeRouter.BuildPing(sessions, Session);
        Assert.Equal(18000, inside[Protocol.PostRaidSettleField]);
        Assert.Equal("postRaidSettleMs", Protocol.PostRaidSettleField);
        // Every older member is still there, so an older client reads the same ping plus one unknown member.
        foreach (string key in before.Keys)
            Assert.True(inside.ContainsKey(key));

        Assert.False(ArenaModeRouter.BuildPing(sessions, Other).ContainsKey(Protocol.PostRaidSettleField));
        Assert.False(ArenaModeRouter.BuildPing(null, Session).ContainsKey(Protocol.PostRaidSettleField));

        clock.Now += TimeSpan.FromSeconds(18);
        Assert.False(ArenaModeRouter.BuildPing(sessions, Session).ContainsKey(Protocol.PostRaidSettleField));
    }
}
