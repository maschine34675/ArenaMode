using Xunit;

namespace ArenaMode.Tests;

/// <summary>
/// Tactical with a PitFireTeam squad (2026-12-18): a kill registers its victim and its living killer again. The
/// client gave a follower the side "Opponent" there, against the roster, and the first kill or death of a follower
/// voided the whole run. The journal of the production buffer, with the side from
/// <see cref="ArenaMode.Session.RewardCaptureBuffer.FixedRosterSide"/>, goes through the real coordinator and
/// settlement, whose code is that of 0.8.0. <see cref="ClientRun"/> stands in for ArenaRewardCapture, which does not
/// compile here: that its Register asks this rule is pinned by tools/RewardClientChecks, not by these tests.
/// </summary>
public sealed partial class RewardRuntimeTests
{
    // Capture point on (the default): own kills only, no round win, whatever the follower does.
    [Fact]
    public async Task AFollowersKillsAndDeathLeaveTheOwnKillsPaid()
    {
        using var f = new Fixture();
        var run = new ClientRun(f, "tactical", "KillsOnly", opponents: 5, ally: true, limit: 0);
        run.Killed(2, ClientRun.Own, 1000);
        run.Killed(3, ClientRun.Ally, 2000);
        run.Killed(ClientRun.Ally, 4, 3000);
        run.Killed(5, ClientRun.Own, 4000);
        Assert.Equal((null, 2, 0, 2000L), await run.End(90_000));
    }

    // Capture point off: the squad's elimination is a win, also with the own player down.
    [Fact]
    public async Task AFollowerCanFinishTheRoundForTheSquad()
    {
        using var f = new Fixture();
        var run = new ClientRun(f, "tactical", "TeamElimination", opponents: 5, ally: true);
        run.Killed(2, ClientRun.Own, 1000);
        run.Killed(ClientRun.Own, 3, 2000);
        for (long body = 3; body <= 6; body++) run.Killed(body, ClientRun.Ally, 1000 * body);
        Assert.Equal((null, 1, 1, 11_000L), await run.End(7000));
    }

    // A whole squad that goes down loses the round; the own kills before that stay paid. The follower's death has no
    // credited killer (a grenade of an earlier life).
    [Fact]
    public async Task ASquadThatIsWipedOutKeepsItsKillsAndLosesTheRound()
    {
        using var f = new Fixture();
        var run = new ClientRun(f, "tactical", "TeamElimination", opponents: 5, ally: true);
        run.Killed(2, ClientRun.Own, 1000);
        run.Death(ClientRun.Ally, null, 2000);
        run.Killed(ClientRun.Own, 3, 3000);
        Assert.Equal((null, 1, 0, 1000L), await run.End(4000));
    }

    // A kill in the frame in which the round timer expires takes the same path (RewardRuntimeTests.TimeLimit.cs).
    [Fact]
    public async Task AFollowersKillInTheExpiryFrameWinsTheRound()
    {
        using var f = new Fixture();
        var run = new ClientRun(f, "tactical", "TeamElimination", opponents: 5, ally: true);
        for (long body = 2; body <= 5; body++) run.Killed(body, ClientRun.Own, 1000 * body);
        run.Killed(ClientRun.Own, 6, 9000);
        run.Killed(6, ClientRun.Ally, TimeLimit + 8);
        Assert.Equal((null, 4, 1, 14_000L), await run.End(TimeLimit + 8));
    }

    // Shooting a follower pays nothing and leaves the other own kills paid.
    [Fact]
    public async Task AnOwnKillOfAFollowerPaysNothing()
    {
        using var f = new Fixture();
        var run = new ClientRun(f, "tactical", "KillsOnly", opponents: 5, ally: true, limit: 0);
        run.Killed(2, ClientRun.Own, 1000);
        run.Killed(ClientRun.Ally, ClientRun.Own, 2000);
        Assert.Equal((null, 1, 0, 1000L), await run.End(90_000));
    }

    // Why the second answer matters: a known body that changes its side voids the run, the own kill included.
    [Fact]
    public async Task AFollowerWithASecondSideCostsTheWholeRun()
    {
        using var f = new Fixture();
        var run = new ClientRun(f, "tactical", "KillsOnly", opponents: 5, ally: true, limit: 0);
        run.Killed(2, ClientRun.Own, 1000);
        run.RegisterAgain(ClientRun.Ally, "Opponent");
        Assert.Equal((null, 0, 0, 0L), await run.End(90_000));
    }
}
