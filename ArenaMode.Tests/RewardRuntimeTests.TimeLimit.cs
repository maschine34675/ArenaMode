using ArenaMode.Server.Rewards;
using ArenaMode.Session;
using ArenaMode.Shared;
using Xunit;

namespace ArenaMode.Tests;

/// <summary>
/// Deaths in the frame of the time limit (2026-12-18): what the client's journal (the production
/// <see cref="RewardCaptureBuffer"/> and its <see cref="RewardCaptureBuffer.TimeDeath"/> rule) sends, through the
/// real coordinator and settlement. The server refuses a whole final report for one death past its deadline, and it
/// pays what the remaining evidence says, so every case pins both halves: the run is accepted, and it pays exactly
/// what the mode decided. <see cref="ClientRun"/> takes the place of ArenaRewardCapture's four paths, which do not
/// compile outside the game; tools/RewardClientChecks pins that they use the same rule.
/// </summary>
public sealed partial class RewardRuntimeTests
{
    private const long TimeLimit = 60_000;

    private sealed class ClientRun
    {
        internal const long Own = 1, Ally = 90;
        private readonly Fixture _fixture;
        private readonly RewardCaptureBuffer _buffer;
        private readonly string _rule;
        private readonly long _limit;
        private readonly bool _fixedRoster;

        internal ClientRun(Fixture fixture, string mode, string rule, int opponents, bool ally = false, int target = 0, long limit = TimeLimit)
        {
            const string own = "aaaaaaaaaaaaaaaaaaaaaaaa";
            _fixture = fixture;
            _rule = rule;
            _limit = limit;
            _fixedRoster = mode == "tactical";
            fixture.Coordinator.ObserveSnapshot(Fixture.ProfileId, fixture.Profile);
            var arm = Guid.NewGuid().ToString("N");
            var native = Protocol.BuildNativeEndIdentity("native-time-limit", arm);
            var begin = fixture.Coordinator.Begin(Fixture.ProfileId, arm, native, own, mode,
                rule == "TeamElimination" || mode == "tactical" && ally, rule == "FreeForAllScore",
                new() { ArmToken = arm, NativeEndIdentity = native, Mode = mode, Rule = rule, KillTarget = target, TimeLimitMilliseconds = limit });
            Assert.True(begin.Accepted, begin.Reason);
            _buffer = new RewardCaptureBuffer(begin.RunId, arm, native);
            _buffer.BeginRound(1);
            bool everyoneAlone = rule == "FreeForAllScore";
            _buffer.Register(Own, own, everyoneAlone ? "Individual" : "Friendly", 0);
            for (int body = 2; body <= opponents + 1; body++)
                _buffer.Register(body, body.ToString("x24"), everyoneAlone ? "Individual" : "Opponent", 0);
            if (ally) _buffer.Register(Ally, Ally.ToString("x24"), "Friendly", 0);
        }

        /// <summary>A kill, or a death without a kill report, as the capture records it.</summary>
        internal void Death(long victim, long? killer, long at, bool live = true)
        {
            _buffer.Advance(at);
            switch (RewardCaptureBuffer.TimeDeath(_rule, _limit, at, live))
            {
                case RewardDeathTiming.Drop: return;
                case RewardDeathTiming.AtLimit: at = _limit; break;
            }
            Record(victim, killer, at);
        }

        /// <summary>
        /// A killed body as the game reports it: the kill inside Player.OnDead, then the fallback that DeathPatch
        /// queues for every body whose death the journal does not know yet.
        /// </summary>
        internal void Killed(long victim, long killer, long at)
        {
            Death(victim, killer, at);
            if (!_buffer.KnowsDeath(victim)) Death(victim, null, at);
        }

        /// <summary>The same death with the clock's own time, as the capture recorded it before.</summary>
        internal void DeathWithItsOwnTime(long victim, long? killer, long at) { _buffer.Advance(at); Record(victim, killer, at); }

        internal void GiveUp(long at)
        {
            _buffer.Advance(at);
            if (RewardCaptureBuffer.TimeDeath(_rule, _limit, at, live: true) != RewardDeathTiming.Keep) { _buffer.Invalidate(); return; }
            _buffer.Death(Own, null, "LocalForfeit", at);
        }

        internal async Task<(string? Refusal, int Kills, int Wins, long Roubles)> End(long observed)
        {
            _buffer.Advance(observed);
            _buffer.CloseRound();
            var report = _buffer.Finish();
            _fixture.Now = _fixture.Now.AddMinutes(5);
            var response = _fixture.Coordinator.Capture(Fixture.ProfileId, report);
            if (!response.Accepted) return (response.Reason, 0, 0, 0);
            _fixture.RestoreAndPublish(report);
            var paid = (await _fixture.Process()).Roubles;
            if (report.State == "NoContest") return (null, 0, 0, paid);
            var result = RewardStartupFiles.Read<RewardApprovalDecision>(_fixture.PathOf("decisions/" + report.RunId + ".json")).Evaluation;
            return (null, result.EligibleKills, result.RoundWins, paid);
        }

        /// <summary>The second registration of a body in a kill, with the side the client works out there.</summary>
        internal void RegisterAgain(long body, string side)
            => _buffer.Register(body, _buffer.Current!.Actors.Single(x => x.Body == body).ParticipantId, side, _buffer.Current.ObservedDurationMilliseconds);

        private void Record(long victim, long? killer, long at)
        {
            // A kill registers its victim and its living killer again, the victim also when no killer is credited. The
            // own player is known by its profile; Tactical takes every other side from its roster.
            if (_fixedRoster)
                foreach (long body in killer.HasValue ? new[] { victim, killer.Value } : [victim])
                    RegisterAgain(body, body == Own ? "Friendly" : _buffer.FixedRosterSide(body));
            _buffer.Death(victim, killer, killer.HasValue ? "Combat" : "Environment", at);
        }
    }

    // The score when the clock ran out, and whether the mode called it a win.
    [Theory]
    [InlineData("teamdeathmatch", "TeamScore", 2, 1, 1)]
    [InlineData("teamdeathmatch", "TeamScore", 1, 1, 0)]
    [InlineData("deathmatch", "FreeForAllScore", 2, 1, 1)]
    [InlineData("deathmatch", "FreeForAllScore", 1, 1, 0)]
    [InlineData("deathmatch", "LocalTarget", 2, 1, 0)]
    public async Task AnOwnDeathAtTheTimeLimitPaysTheScoreTheModeSettled(string mode, string rule, int own, int against, int wins)
    {
        async Task<(string? Refusal, int Kills, int Wins, long Roubles)> Play(bool asRecordedBefore)
        {
            using var f = new Fixture();
            bool teams = rule == "TeamScore";
            var run = new ClientRun(f, mode, rule, opponents: 4, ally: teams, target: 50);
            for (int i = 0; i < own; i++) run.Death(2 + i, ClientRun.Own, 1000 + i);
            for (int i = 0; i < against; i++) run.Death(teams ? ClientRun.Ally : 4, 5, 2000 + i);
            // The match is over on its clock; the kill report of this frame names the own body as the victim.
            if (asRecordedBefore) run.DeathWithItsOwnTime(ClientRun.Own, 5, TimeLimit);
            else run.Death(ClientRun.Own, 5, TimeLimit, live: false);
            return await run.End(TimeLimit);
        }

        Assert.Equal((null, own, wins, own * 1000L + wins * 10_000L), await Play(asRecordedBefore: false));
        Assert.Equal("event-after-time-limit", (await Play(asRecordedBefore: true)).Refusal);
    }

    // A bot that dies without a kill report scores nothing in Team Deathmatch and Deathmatch, at the limit or not.
    [Theory]
    [InlineData("teamdeathmatch", "TeamScore")]
    [InlineData("deathmatch", "FreeForAllScore")]
    public async Task AnUnreportedDeathAtTheTimeLimitChangesNoScore(string mode, string rule)
    {
        using var f = new Fixture();
        var run = new ClientRun(f, mode, rule, opponents: 3, target: 50);
        run.Death(2, ClientRun.Own, 1000);
        run.Death(3, null, TimeLimit);
        Assert.Equal((null, 1, 1, 11_000L), await run.End(TimeLimit));

        using var before = new Fixture();
        run = new ClientRun(before, mode, rule, opponents: 3, target: 50);
        run.Death(2, ClientRun.Own, 1000);
        run.DeathWithItsOwnTime(3, null, TimeLimit);
        Assert.Equal("event-after-time-limit", (await run.End(TimeLimit)).Refusal);
    }

    // Any kill in the frame of the limit, not only an unreported death: the kill path always dropped it, but the body
    // then came back through the fallback, which stamped it on the limit and cost the whole run.
    [Theory]
    [InlineData("teamdeathmatch", "TeamScore", 3, 1)]
    [InlineData("deathmatch", "FreeForAllScore", 3, 1)]
    [InlineData("tactical", "SoloElimination", 5, 0)]
    public async Task AKillInTheFrameOfTheLimitDoesNotComeBackThroughTheFallback(string mode, string rule, int opponents, int wins)
    {
        int target = rule == "SoloElimination" ? 0 : 50;
        using var f = new Fixture();
        var run = new ClientRun(f, mode, rule, opponents, target: target);
        run.Killed(2, ClientRun.Own, 1000);
        run.Killed(3, ClientRun.Own, TimeLimit);
        Assert.Equal((null, 1, wins, 1000L + wins * 10_000L), await run.End(TimeLimit));

        using var before = new Fixture();
        run = new ClientRun(before, mode, rule, opponents, target: target);
        run.Killed(2, ClientRun.Own, 1000);
        run.Death(3, ClientRun.Own, TimeLimit);
        run.DeathWithItsOwnTime(3, null, TimeLimit);
        Assert.Equal("event-after-time-limit", (await run.End(TimeLimit)).Refusal);
    }

    // Solo Tactical settles the timeout before the elimination: the last opponent dying in that frame does not turn
    // the lost round into a won one, and an own death in it is the loss it already was.
    [Theory]
    [InlineData(6L, null, 60_000L)]
    [InlineData(6L, 1L, 60_000L)]
    [InlineData(1L, 6L, 60_012L)]
    public async Task ASoloRoundThatRanOutOfTimeStaysLost(long victim, long? killer, long at)
    {
        using var f = new Fixture();
        var run = new ClientRun(f, "tactical", "SoloElimination", opponents: 5);
        for (long body = 2; body <= 5; body++) run.Death(body, ClientRun.Own, 1000 * body);
        run.Death(victim, killer, at, live: victim != ClientRun.Own);
        Assert.Equal((null, 4, 0, 4000L), await run.End(at));
    }

    // Why such a death is dropped and not moved below the limit: there it is the elimination win the mode did not give.
    [Fact]
    public async Task ALateSoloDeathMovedBelowTheLimitWouldPayAWin()
    {
        using var f = new Fixture();
        var run = new ClientRun(f, "tactical", "SoloElimination", opponents: 5);
        for (long body = 2; body <= 5; body++) run.Death(body, ClientRun.Own, 1000 * body);
        run.DeathWithItsOwnTime(6, null, TimeLimit - 1);
        Assert.Equal((null, 4, 1, 14_000L), await run.End(TimeLimit));
    }

    // PvP Team Arena compares the survivors when its timer expires, deaths of the expiry frame included. Two against
    // one is a win; the ally who died in that frame makes it one against one, a draw.
    [Fact]
    public async Task AnAllyWhoDiesInTheExpiryFrameIsNoSurvivor()
    {
        async Task<(string? Refusal, int Kills, int Wins, long Roubles)> Play(Action<ClientRun> expiryFrame)
        {
            using var f = new Fixture();
            var run = new ClientRun(f, "tactical", "TeamElimination", opponents: 5, ally: true);
            for (long body = 2; body <= 5; body++) run.Death(body, ClientRun.Own, 1000 * body);
            expiryFrame(run);
            return await run.End(TimeLimit + 8);
        }

        Assert.Equal((null, 4, 1, 14_000L), await Play(_ => { }));
        Assert.Equal((null, 4, 0, 4000L), await Play(run => run.Killed(ClientRun.Ally, 6, TimeLimit + 8)));
        Assert.Equal((null, 4, 0, 4000L), await Play(run => run.Death(ClientRun.Ally, null, TimeLimit + 8)));
        // After the result the mode has counted already: a death then is not part of the comparison.
        Assert.Equal((null, 4, 1, 14_000L), await Play(run => run.Death(ClientRun.Own, 6, TimeLimit + 8, live: false)));
        Assert.Equal((null, 4, 1, 14_000L), await Play(run => run.Death(ClientRun.Own, 6, TimeLimit, live: false)));
        Assert.Equal("event-after-time-limit", (await Play(run => run.DeathWithItsOwnTime(ClientRun.Ally, 6, TimeLimit + 8))).Refusal);
    }

    // The team mode checks the elimination before its timer, so the last opponent killed in the expiry frame wins.
    [Fact]
    public async Task TheLastOpponentKilledInTheExpiryFrameWinsTheTeamRound()
    {
        using var f = new Fixture();
        var run = new ClientRun(f, "tactical", "TeamElimination", opponents: 5, ally: true);
        for (long body = 2; body <= 5; body++) run.Death(body, ClientRun.Own, 1000 * body);
        run.Death(ClientRun.Ally, 6, 9000);
        run.Killed(6, ClientRun.Own, TimeLimit + 8);
        Assert.Equal((null, 5, 1, 15_000L), await run.End(TimeLimit + 8));
    }

    // A give-up scores one for the opponents: 1:0 becomes a draw. The mode refuses it from the limit on; should one be
    // captured there after all, the run is void. Dropping it like another late death would pay 1:0 as a win.
    [Theory]
    [InlineData(59_999L, 1, 0, 1000L)]
    [InlineData(60_000L, 0, 0, 0L)]
    public async Task AGiveUpNeverLeavesAWinBehind(long at, int kills, int wins, long roubles)
    {
        using var f = new Fixture();
        var run = new ClientRun(f, "teamdeathmatch", "TeamScore", opponents: 3, target: 50);
        run.Death(2, ClientRun.Own, 1000);
        run.GiveUp(at);
        Assert.Equal((null, kills, wins, roubles), await run.End(TimeLimit));
    }
}
