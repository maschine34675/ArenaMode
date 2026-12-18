using ArenaMode.Session;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

internal static class Program
{
    private static int _assertions;
    private const string Local = "aaaaaaaaaaaaaaaaaaaaaaaa", Enemy = "bbbbbbbbbbbbbbbbbbbbbbbb";
    private static void Check(bool value, string reason)
    { _assertions++; if (!value) throw new InvalidOperationException("FAIL: " + reason); }
    private static RewardCaptureBuffer Fresh()
    {
        var b = new RewardCaptureBuffer("11111111111111111111111111111111", "22222222222222222222222222222222", "native|arenamode:22222222222222222222222222222222");
        b.BeginRound(1); b.Advance(1000);
        b.Register(1, Local, "Friendly", 0); b.Register(2, Enemy, "Opponent", 0);
        return b;
    }
    public static void Main()
    {
        var normal = Fresh();
        normal.Death(2, 1, "Combat", 500);
        normal.Death(2, 1, "Combat", 500);
        Check(normal.Current.Deaths.Count == 1, "Repeated native death inflated the reward journal");
        Check(normal.Current.Deaths[0].Sequence == 1, "Duplicate native death consumed sequence");
        var packet = normal.Finish();
        var before = JsonSerializer.Serialize(packet);
        normal.Advance(2000); normal.Register(3, Enemy, "Opponent", 1500); normal.Death(1, 2, "Combat", 1500);
        normal.BeginRound(2); normal.Invalidate(); normal.CloseRound();
        Check(ReferenceEquals(packet, normal.Finish()), "Final retry changed object");
        Check(before == JsonSerializer.Serialize(normal.Finish()), "Final retry changed payload");
        Check(packet.Final && packet.Revision == 1, "Final upload was not a fixed revision");
        Check(!packet.Rounds[0].Closed, "Normal mid-round exit asserted a completed scoring round");

        var finished = Fresh(); finished.CloseRound();
        Check(finished.Finish().Rounds[0].Closed, "Natural completed-round evidence was lost");
        var forfeit = Fresh(); forfeit.Death(1, null, "Environment", 500); forfeit.Death(1, null, "LocalForfeit", 500);
        Check(forfeit.Current.Deaths.Count == 1 && forfeit.Current.Deaths[0].Kind == "LocalForfeit", "Give-up was double counted or not upgraded");
        Check(forfeit.Current.Deaths[0].KillerBody == null, "Give-up invented a credited opponent");

        var reusedBody = Fresh(); reusedBody.Register(1, Enemy, "Friendly", 0);
        Check(reusedBody.Packet.State == "NoContest", "A physical body changed native participant");
        var side = Fresh(); side.Register(2, Enemy, "Friendly", 0);
        Check(side.Packet.State == "NoContest", "A physical body changed affiliation");
        var unknown = Fresh(); unknown.Death(2, 77, "Combat", 500);
        Check(unknown.Packet.State == "NoContest" && unknown.Current.Deaths.Count == 0, "Unknown attacker accepted");
        // Issue 2: a tripwire or grenade of a life that ended before the round saw it (the body is dead in the
        // world, the round never registered it) is a death scored for nobody, not a void; a living or a known
        // killer keeps its credit, and only a living unknown one still voids through Death.
        var late = Fresh();
        Check(late.CreditedKiller(77, aliveInWorld: false) == null, "Posthumous credit of an earlier life kept a killer");
        Check(late.CreditedKiller(77, aliveInWorld: true) == 77, "A registered unknown killer was dropped (the defect detector)");
        Check(late.CreditedKiller(1, aliveInWorld: false) == 1, "A known dead killer lost its credit");
        Check(late.CreditedKiller(1, aliveInWorld: true) == 1, "A known living killer lost its credit");
        Check(late.CreditedKiller(null, aliveInWorld: false) == null, "A killer-less death gained a killer");
        Check(late.CreditedKiller(null, aliveInWorld: true) == null, "A killer-less death of a living world gained a killer");
        long? lateKiller = late.CreditedKiller(77, aliveInWorld: false);
        late.Death(2, lateKiller, lateKiller.HasValue ? "Combat" : "Environment", 500);
        Check(late.Packet.State == "Completed" && late.Current.Deaths.Single().KillerBody == null && late.Current.Deaths.Single().Kind == "Environment",
            "Posthumous kill of an earlier life was not recorded as a killer-less death");
        late.Death(2, null, "Environment", 500);
        Check(late.Packet.State == "Completed" && late.Current.Deaths.Count == 1, "The environment fallback after the late credit changed the outcome");
        var fallbackFirst = Fresh(); fallbackFirst.Death(2, null, "Environment", 500);
        long? afterFallback = fallbackFirst.CreditedKiller(77, aliveInWorld: false);
        fallbackFirst.Death(2, afterFallback, afterFallback.HasValue ? "Combat" : "Environment", 500);
        Check(fallbackFirst.Packet.State == "Completed" && fallbackFirst.Current.Deaths.Count == 1, "The late credit after the environment fallback changed the outcome");
        var registeredUnknown = Fresh(); long? kept = registeredUnknown.CreditedKiller(77, aliveInWorld: true);
        registeredUnknown.Death(2, kept, "Combat", 500);
        Check(registeredUnknown.Packet.State == "NoContest", "A registered body unknown to the round was accepted as a killer");
        var unknownVictim = Fresh(); unknownVictim.Death(77, 1, "Combat", 500);
        Check(unknownVictim.Packet.State == "NoContest", "Unknown victim accepted");
        var changedDeath = Fresh(); changedDeath.Death(2, 1, "Combat", 500); changedDeath.Death(2, null, "Environment", 500);
        Check(changedDeath.Packet.State == "NoContest", "Changed duplicate death was accepted");
        var backward = Fresh(); backward.Advance(999);
        Check(backward.Packet.State == "NoContest", "Round time went backwards");
        var outside = Fresh(); outside.Death(2, 1, "Combat", 1001);
        Check(outside.Packet.State == "NoContest", "Future fatal event accepted");
        var outOfOrder = Fresh(); outOfOrder.Death(2, 1, "Combat", 700); outOfOrder.Death(1, null, "Environment", 600);
        Check(outOfOrder.Packet.State == "NoContest", "Fatal event ordering changed");
        var spawn = Fresh(); spawn.Register(3, Enemy, "Opponent", 1001);
        Check(spawn.Packet.State == "NoContest", "Future activation accepted");

        var rounds = Fresh(); rounds.Death(2, 1, "Combat", 500); rounds.CloseRound(); rounds.BeginRound(2); rounds.Advance(100);
        // A surviving local Player wrapper can participate in a new round. The
        // server issues a distinct life identity for (run, round, physical body).
        rounds.Register(1, Local, "Friendly", 0); rounds.Register(3, Enemy, "Opponent", 0);
        rounds.Death(3, 1, "Combat", 99);
        Check(rounds.Packet.Rounds.Count == 2 && rounds.Packet.Rounds[0].Closed, "Round transition lost closure");
        Check(rounds.Current.Deaths.Single().Sequence == 2, "Death sequence reset across rounds");
        Check(rounds.Packet.State == "Completed", "Surviving physical wrapper invalidated next round");
        var skipped = Fresh(); skipped.BeginRound(3);
        Check(skipped.Packet.State == "NoContest", "Skipped scoring round accepted");
        var cap = Fresh(); for (int n = 2; n <= RewardCaptureBuffer.MaxRounds + 1; n++) cap.BeginRound(n);
        Check(cap.Packet.State == "NoContest" && cap.Packet.Rounds.Count == RewardCaptureBuffer.MaxRounds, "Round capacity was unbounded");
        var lives = Fresh(); for (int i = 3; i <= RewardCaptureBuffer.MaxLives + 1; i++) lives.Register(i, Enemy, "Opponent", 0);
        Check(lives.Packet.State == "NoContest" && lives.Current.Actors.Count == RewardCaptureBuffer.MaxLives, "Physical life capacity was unbounded");
        var wallClock = Fresh(); wallClock.Advance(86400001);
        Check(wallClock.Packet.State == "NoContest", "Maximum observed duration was unbounded");
        var noContest = Fresh(); noContest.Invalidate(); noContest.Death(2, 1, "Combat", 500);
        Check(noContest.Finish().State == "NoContest", "A later valid kill erased the no-contest outcome");

        FixedRosterSides();
        DeathDeadline();
        CaptureCallSites();
        Console.WriteLine($"REWARD_CLIENT_CHECKS passed={_assertions} failed=0");
    }

    // Tactical with a PitFireTeam squad (2026-12-18): the roster registers a follower as friendly, and every kill
    // registers its victim and its living killer again. The second answer has to be the roster's, or the first kill
    // or death of a follower voids the whole run.
    private static void FixedRosterSides()
    {
        const string Follower = "cccccccccccccccccccccccc";
        static RewardCaptureBuffer Squad() { var b = Fresh(); b.Register(3, Follower, "Friendly", 0); return b; }
        // ArenaRewardCapture.Kill for two bodies of the roster; the local player (body 1) is known by its profile.
        static RewardCaptureBuffer Kill(RewardCaptureBuffer b, long victim, long killer, long at)
        {
            foreach (var actor in b.Current.Actors.Where(x => x.Body == victim || x.Body == killer).ToArray())
                b.Register(actor.Body, actor.ParticipantId, actor.Body == 1 ? "Friendly" : b.FixedRosterSide(actor.Body), b.Current.ObservedDurationMilliseconds);
            b.Death(victim, killer, "Combat", at);
            return b;
        }

        var kill = Kill(Squad(), victim: 2, killer: 3, at: 500);
        Check(kill.Packet.State == "Completed" && kill.Current.Deaths.Single().KillerBody == 3, "A follower's kill voided the run");
        var death = Kill(Squad(), victim: 3, killer: 2, at: 500);
        Check(death.Packet.State == "Completed" && death.Current.Deaths.Single().VictimBody == 3, "A follower's death voided the run");
        Check(Kill(Squad(), victim: 2, killer: 1, at: 500).Packet.State == "Completed", "A kill by the local player voided the squad's run");
        // The killer may be dead by then: a grenade of the opponent the follower shot.
        Check(Kill(kill, victim: 1, killer: 2, at: 700).Packet.State == "Completed", "The local player's death voided the squad's run");
        Check(kill.Current.Actors.Count == 3 && kill.Current.Actors.Select(x => x.Side).SequenceEqual(new[] { "Friendly", "Opponent", "Friendly" }),
            "A kill changed the roster");
        Check(Squad().FixedRosterSide(77) == "Opponent", "A body outside the roster was not an opponent");
    }

    // The deadline of a recorded death (2026-12-18), against the server's rule in RewardResultValidator: no death at
    // or past the limit under a scoring rule, none past it under TeamElimination. The settlement of what the buffer
    // then sends is in ArenaMode.Tests/RewardRuntimeTests.TimeLimit.cs.
    private static void DeathDeadline()
    {
        const long limit = 60000;
        // The time the journal gets, null for a death that is left out.
        static long? Recorded(string rule, long at, bool live, long limit) => RewardCaptureBuffer.TimeDeath(rule, limit, at, live) switch
        {
            RewardDeathTiming.Keep => at,
            RewardDeathTiming.AtLimit => limit,
            _ => null
        };
        foreach (bool live in new[] { true, false })
        {
            foreach (string rule in new[] { "TeamScore", "FreeForAllScore", "LocalTarget", "SoloElimination" })
            {
                Check(Recorded(rule, limit - 1, live, limit) == limit - 1, "A scoring round lost a death before its limit");
                Check(Recorded(rule, limit, live, limit) == null && Recorded(rule, limit + 12, live, limit) == null,
                    "A scoring round reported a death at or past its limit");
            }
            Check(Recorded("TeamElimination", limit - 1, live, limit) == limit - 1, "A team round lost a death before its limit");
            foreach (string rule in new[] { "KillsOnly", "TeamScore", "FreeForAllScore", "LocalTarget", "TeamElimination" })
                Check(Recorded(rule, 86400000, live, 0) == 86400000, "A round without a limit lost a death");
        }
        Check(Recorded("TeamElimination", limit, true, limit) != null && Recorded("TeamElimination", limit + 8, true, limit) != null,
            "A body that died in the running team round was reported as a survivor");
        Check(Recorded("TeamElimination", limit, true, limit) == limit && Recorded("TeamElimination", limit + 8, true, limit) == limit,
            "A team death kept a time past the limit");
        Check(Recorded("TeamElimination", limit, false, limit) == null && Recorded("TeamElimination", limit + 8, false, limit) == null,
            "A death after the team result was reported");
    }

    // ArenaRewardCapture.cs needs the game's types, so its call sites are pinned as text: whole statement blocks,
    // without comments and with every run of white space as one space. The file comes from
    // ARENA_REWARD_CAPTURE_SOURCE when a source fault supplies a copy.
    private static void CaptureCallSites()
    {
        string root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "AGENTS.md"))) root = Directory.GetParent(root)?.FullName ?? throw new InvalidOperationException("Repository missing");
        string source = File.ReadAllText(Environment.GetEnvironmentVariable("ARENA_REWARD_CAPTURE_SOURCE")
            ?? Path.Combine(root, "ArenaMode.Client/Session/ArenaRewardCapture.cs")).Replace("\r\n", "\n");
        source = Regex.Replace(source, @"/\*.*?\*/|//[^\n]*", "", RegexOptions.Singleline);
        static string Flat(string text) => Regex.Replace(text, @"\s+", " ");
        // From the signature to the closing brace in the column of the member.
        string Member(string signature, string indent = "    ")
        {
            int start = source.IndexOf("\n" + indent + signature, StringComparison.Ordinal);
            int end = start < 0 ? -1 : source.IndexOf("\n" + indent + "}\n", start, StringComparison.Ordinal);
            if (end < 0 || source.IndexOf("\n" + indent + signature, start + 1, StringComparison.Ordinal) >= 0)
                throw new InvalidOperationException("FAIL: Capture member missing or ambiguous: " + signature);
            return Flat(source.Substring(start, end + indent.Length + 2 - start));
        }
        string observe = Member("internal static void Observe()"), kill = Member("internal static void Kill(ArenaKill kill)");

        // The two fatal-event paths take the credit from the world's living bodies (issue 2).
        Check(kill.Contains("long? lastKiller = CreditedKiller(kill, AliveInWorld(kill.KillerBodyId));")
            && kill.Contains("if (body == kill.KillerBodyId && alive) killerAlive = true; "
                + "if (body == kill.VictimBodyId || body == kill.KillerBodyId && alive) Register(player); } "
                + "long? killer = CreditedKiller(kill, killerAlive);")
            && Member("private static bool AliveInWorld(long body)").Contains("return player.HealthController?.IsAlive == true;"),
            "A kill no longer takes its credit from the living bodies");
        // Tactical takes the side of a body in a kill from its roster, which every observation hands over with the
        // sides it was built with (FixedRosterSides). The other modes classify a body themselves.
        Check(Member("private static void Register(Player player, string explicitSide = null, bool initialRoster = false)").EndsWith(
                "{ if (player == null || _buffer?.Current == null) return; "
                + "string side = explicitSide; if (side == null) { "
                + "if (_selection.Rule == \"FreeForAllScore\") side = \"Individual\"; "
                + "else if (player.ProfileId == _game.ProfileId) side = \"Friendly\"; "
                + "else if (_match.Mode is TeamDeathmatchMode team) { if (!team.TryRewardSide(player, out side)) return; } "
                + "else if (_match.Mode is TacticalMode) side = _buffer.FixedRosterSide(ArenaHitHistory.BodyId(player)); "
                + "else if (_match.Mode is ZombieMode zombies && zombies.IsRewardFriendly(player)) side = \"Friendly\"; "
                + "else side = \"Opponent\"; } "
                + "_buffer.Register(ArenaHitHistory.BodyId(player), player.ProfileId, side, initialRoster ? 0 : _buffer.Current.ObservedDurationMilliseconds); }")
            && observe.Contains("foreach (var actor in state.FixedRoster) Register(actor.Player, actor.Side, true);"),
            "A Tactical kill no longer takes the side from the roster");
        // Issue 5: a round that ended on its time limit reaches the server with at least the full limit.
        Check(observe.Contains("_buffer.Advance(Math.Max(Milliseconds(_activeSeconds), state.MinimumElapsedMilliseconds));"),
            "The observation lost the lower bound of a time-limit finish");

        // Every recorded death asks the deadline rule, with the rule and the limit the run was started with.
        Check(Member("private static bool TryTimeDeath(bool live, out long at)").EndsWith("{ at = _buffer.Current.ObservedDurationMilliseconds; "
                + "switch (RewardCaptureBuffer.TimeDeath(_selection.Rule, _selection.TimeLimitMilliseconds, at, live)) { "
                + "case RewardDeathTiming.Keep: return true; "
                + "case RewardDeathTiming.AtLimit: at = _selection.TimeLimitMilliseconds; return true; "
                + "default: return false; } }"),
            "The capture no longer turns the deadline rule into the recorded time");
        Check(Regex.Matches(source, @"\.Death\(").Count == 4, "A death is recorded on a path these checks do not know");
        Check(observe.Contains("if (pending.Value.Administrative) _buffer.Invalidate(); "
                + "else if (TryTimeDeath(pending.Value.Live, out long at)) _buffer.Death(pending.Key, null, \"Environment\", at); } } "
                + "PendingDeaths.Clear();"),
            "A death without a kill report no longer obeys the deadline");
        Check(kill.Contains("_buffer.Advance(Milliseconds(_activeSeconds)); if (TryTimeDeath(live: false, out long lastAt)) { "
                + "long? lastKiller = CreditedKiller(kill, AliveInWorld(kill.KillerBodyId)); "
                + "_buffer.Death(kill.VictimBodyId, lastKiller, lastKiller.HasValue ? \"Combat\" : \"Environment\", lastAt); } Observe(); return; }"),
            "The own death after the result no longer obeys the deadline");
        Check(kill.Contains("{ PendingDeaths.Remove(kill.VictimBodyId); var state = ArenaRewardModeState.Read(_match.Mode);")
            && kill.Contains("Observe(); var round = _buffer.Current; if (round == null || round.Closed) return; if (!TryTimeDeath(live: true, out long at)) return; bool killerAlive = false;")
            && kill.Contains("_buffer.Death(kill.VictimBodyId, killer, killer.HasValue ? \"Combat\" : \"Environment\", at); }")
            && !Regex.IsMatch(kill, @"\bat\s*[-+]?="),
            "A kill no longer obeys the deadline");
        // A give-up scored for the opponents: past the deadline it voids the run, it is never just left out.
        Check(Member("internal static void LocalForfeit(Player player)").EndsWith(" Observe(); Register(player, \"Friendly\"); "
                + "long at = _buffer.Current?.ObservedDurationMilliseconds ?? 0; "
                + "if (RewardCaptureBuffer.TimeDeath(_selection.Rule, _selection.TimeLimitMilliseconds, at, live: true) != RewardDeathTiming.Keep) "
                + "{ Invalidate(\"a give-up was captured at or past the time limit\"); return; } "
                + "_buffer.Death(ArenaHitHistory.BodyId(player), null, \"LocalForfeit\", at); }"),
            "A give-up past the deadline no longer voids the run");
        // Whether a queued death belongs to the running round is what DeathPatch read before the native death.
        Check(Member("private static void Prefix(Player __instance, out bool __state)", "        ")
                .EndsWith("{ __state = false; if (_buffer == null || _stopFrozen || _buffer.Packet.Final || _match == null "
                    + "|| _game?.Status != GameStatus.Started) return; "
                    + "try { __state = ArenaRewardModeState.Read(_match.Mode).Active; } catch { _buffer.Invalidate(); } }")
            && Member("private static void Postfix(Player __instance, bool __state, bool __runOriginal)", "        ") is var postfix
            && postfix.Contains("{ if (!__state || !__runOriginal || __instance?.HealthController?.IsAlive != false) return; try {") && postfix.Contains("QueueDeath(__instance, administrative, live: true);")
            && Regex.Matches(source, @"\bQueueDeath\(").Count == 3
            && Member("internal static void NoticeLocalDeath(Player player)").EndsWith(" QueueDeath(player, administrative: false, live: false); }")
            && Member("private static void QueueDeath(Player player, bool administrative, bool live)").EndsWith(" if (!_buffer.KnowsActor(body)) return; "
                + "live |= PendingDeaths.TryGetValue(body, out var queued) && queued.Round == _buffer.Current.Number && queued.Live; "
                + "PendingDeaths[body] = (_buffer.Current.Number, administrative, live); }"),
            "A queued death no longer knows whether its round was running");
    }
}
