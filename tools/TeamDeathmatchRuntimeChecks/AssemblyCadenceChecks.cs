using ArenaMode.Bots;
using ArenaMode.Modes;
using ArenaMode.Respawn;
using EFT;
using UnityEngine;

// The 0.25 s start checks and the assembly timer (2026-11-29): what runs between two 1 Hz ticks and what must not.
internal static partial class Program
{
    private static void AssemblyCadenceAndTimer()
    {
        FastReadyAndCountdown(domination: false);
        FastReadyAndCountdown(domination: true);
        FastGatePolling();
        FastTickKeepsOneHertzDuties();
        FastTickWaitsForACleanFullTick();
        AssemblyTimerText();
    }

    private static Raid FullRosterBehindKitSwap(bool domination)
    {
        var raid = new Raid(size: 2, domination: domination);
        BurstSpawnService.OnRequest = request =>
        {
            Deliver(request, EBotState.Active);
            request.DispatchFinished(true);
        };
        LiveKitRespawn.IsInitialSwapPending = true;
        for (int tick = 0; tick < 8; tick++) raid.Step(Time.time + 1);
        return raid;
    }

    // Readiness that appears between two 1 Hz ticks starts the countdown at the next 0.25 s check, and the countdown
    // end releases combat without waiting for the next full tick.
    private static void FastReadyAndCountdown(bool domination)
    {
        string kind = domination ? "DOM" : "TDM";
        var raid = FullRosterBehindKitSwap(domination);
        Check(raid.Mode.TryGetMatchNotice(out string heading, out _) && heading.StartsWith("ASSEMBLING TEAMS", StringComparison.Ordinal),
            kind + " FAST: a full roster behind the kit swap is still assembling");
        int summaries = TeamPreparationProbe.Summaries;
        LiveKitRespawn.IsInitialSwapPending = false;
        float lastFull = Time.time;
        raid.Step(lastFull + 0.1f);
        Check(raid.Mode.TryGetMatchNotice(out heading, out _) && heading.StartsWith("ASSEMBLING TEAMS", StringComparison.Ordinal),
            kind + " FAST: no start check before 0.25 s have passed");
        float countdownAt = lastFull + 0.3f;
        raid.Step(countdownAt);
        Check(raid.Mode.TryGetMatchNotice(out heading, out _) && heading.Contains("MATCH STARTS IN"),
            kind + " FAST: readiness between two roster ticks starts the countdown at the next 0.25 s check");
        float liveAt = -1f;
        for (float at = countdownAt + 0.25f; at < countdownAt + 6f; at += 0.25f)
        {
            raid.Step(at);
            if (raid.Mode.InitialRosterReady) { liveAt = at; break; }
        }
        Check(liveAt >= countdownAt + TeamDeathmatchMatchPolicy.CountdownSeconds,
            kind + " FAST: the countdown is never shortened");
        Check(liveAt <= countdownAt + TeamDeathmatchMatchPolicy.CountdownSeconds + 0.25f + 0.001f,
            kind + " FAST: the countdown end releases combat at the next 0.25 s check, not the next roster tick");
        Check(TeamPreparationProbe.Summaries == summaries + 1, kind + " FAST: one assembly summary when the match goes live");
        raid.Step(liveAt + 2);
        Check(TeamPreparationProbe.Summaries == summaries + 1, kind + " FAST: the summary is written once");
    }

    // TryOpenForCombat is polled on the fast cadence until the gates are open; it must not be entered earlier than the
    // countdown end and a live match never calls it again.
    private static void FastGatePolling()
    {
        var raid = AssembleForCountdown();
        ArenaTeamBoxRuntime.OpenAllowed = false;
        ArenaTeamBoxRuntime.GatesOpening = true;
        float end = Time.time + TeamDeathmatchMatchPolicy.CountdownSeconds;
        int before = ArenaTeamBoxRuntime.OpenCalls;
        for (float at = Time.time + 0.25f; at < end - 0.001f; at += 0.25f) raid.Step(at);
        Check(ArenaTeamBoxRuntime.OpenCalls == before, "FAST GATES: no opening poll before the countdown end");
        for (int step = 0; step < 6; step++) raid.Step(Time.time + 0.25f);
        Check(ArenaTeamBoxRuntime.OpenCalls - before >= 4 && !raid.Mode.InitialRosterReady,
            "FAST GATES: the opening is polled every 0.25 s after the countdown end and never goes live early");
        ArenaTeamBoxRuntime.OpenAllowed = true;
        ArenaTeamBoxRuntime.GatesOpening = false;
        raid.Step(Time.time + 0.25f);
        Check(raid.Mode.InitialRosterReady, "FAST GATES: the first poll that finds the gates open starts the match");
        int opens = ArenaTeamBoxRuntime.OpenCalls;
        raid.Step(Time.time + 0.25f);
        raid.Step(Time.time + 0.25f);
        Check(ArenaTeamBoxRuntime.OpenCalls == opens, "FAST GATES: a live match never polls the gates again");
        ArenaTeamBoxRuntime.Reset();
    }

    // Losing readiness resets the countdown at the fast check; refill, retirement and every other duty wait for the
    // next full tick.
    private static void FastTickKeepsOneHertzDuties()
    {
        var raid = AssembleForCountdown();
        int requests = BurstSpawnService.Requests.Count;
        var friend = raid.Bots.First(bot => bot.HealthController.IsAlive && bot.Profile.Info.Side == raid.Local.Profile.Info.Side);
        friend.HealthController.IsAlive = false;
        raid.Step(Time.time + 0.3f);
        Check(BurstSpawnService.Requests.Count == requests,
            "FAST: refill stays on the 1 Hz tick (no request between two roster ticks)");
        Check(raid.Mode.TryGetMatchNotice(out string heading, out _) && heading.StartsWith("ASSEMBLING TEAMS", StringComparison.Ordinal),
            "FAST: losing a bot resets the countdown at the next 0.25 s check (the policy's countdown reset still applies)");
        raid.Step(Time.time + 1f);
        Check(BurstSpawnService.Requests.Count > requests, "FAST: the next full tick refills the missing bot");
    }

    // A full tick that stopped early (unreadable native roster) must not be overruled by a fast check.
    private static void FastTickWaitsForACleanFullTick()
    {
        var raid = AssembleForCountdown();
        var native = raid.Bots;
        raid.Game.BotsController.BotSpawner._bots.BotOwners = null;
        raid.Step(Time.time + 1);
        Check(raid.Mode.TryGetMatchNotice(out string heading, out _) && heading.StartsWith("ASSEMBLING TEAMS", StringComparison.Ordinal),
            "FAST: an unreadable roster resets the countdown at the full tick");
        raid.Step(Time.time + 0.3f);
        Check(raid.Mode.TryGetMatchNotice(out heading, out _) && heading.StartsWith("ASSEMBLING TEAMS", StringComparison.Ordinal),
            "FAST: no fast start check after a full tick that did not finish its validations");
        raid.Game.BotsController.BotSpawner._bots.BotOwners = native;
        raid.Step(Time.time + 1);
        Check(raid.Mode.TryGetMatchNotice(out heading, out _) && heading.Contains("MATCH STARTS IN"),
            "FAST: the next clean full tick restarts the countdown");
    }

    private static void AssemblyTimerText()
    {
        foreach (bool domination in new[] { false, true })
        {
            string kind = domination ? "DOM" : "TDM";
            BurstSpawnService.OnRequest = null;
            var raid = new Raid(size: 2, domination: domination);
            float start = Time.time + 1;
            raid.Step(start);
            Check(raid.Mode.TryGetMatchNotice(out string heading, out _) && heading == "ASSEMBLING TEAMS · 0:00"
                && raid.Mode.HudStatusLine.Contains("ASSEMBLING TEAMS · 0:00"), kind + " TIMER: assembly starts at 0:00 (" + heading + ")");
            raid.Step(start + 23);
            Check(raid.Mode.TryGetMatchNotice(out heading, out _) && heading == "ASSEMBLING TEAMS · 0:23"
                && raid.Mode.HudStatusLine.Contains("ASSEMBLING TEAMS · 0:23"), kind + " TIMER: elapsed seconds (" + heading + ")");
            raid.Step(start + 83);
            Check(raid.Mode.HudStatusLine.Contains("ASSEMBLING TEAMS · 1:23"), kind + " TIMER: minutes");
            Check(raid.Mode.TryGetMatchNotice(out _, out string detail) && detail.Contains("Damage and scoring disabled")
                && detail.Contains("/2"), kind + " TIMER: the counts line is unchanged");
        }
        BurstSpawnService.OnRequest = null;
    }
}
