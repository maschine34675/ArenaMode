using ArenaMode.Bots;
using ArenaMode.Modes;
using EFT;
using UnityEngine;

internal static class Program
{
    private static int _checks;
    private static void Check(bool value, string message)
    { if (!value) throw new InvalidOperationException(message); _checks++; }

    private sealed class Attempt
    {
        internal readonly TeamDeathmatchPopulation Population = new(2, true);
        internal readonly TeamDeathmatchPopulation.Ticket Ticket;
        internal readonly BotCreationData Data = new();
        internal int Begins, Observers, Finishes;
        internal bool Handed, Admitted, BeginAfterPreparation, BeginAfterPlacement;
        internal bool ThrowBegin, RefuseBegin, DriftDuringBegin, FullAtSubmit;
        internal Attempt()
        { Harness.Reset(); Population.TryReserve(true, 0, 0f, out Ticket); }
        internal bool Current() => Population.IsCurrent(Ticket, Time.realtimeSinceStartup);
        internal bool Begin()
        {
            Begins++; Harness.Events.Add("begin");
            BeginAfterPreparation = BotCreationData.Pending.Task.IsCompleted;
            BeginAfterPlacement = Harness.RealPlans == 1;
            if (ThrowBegin) throw new InvalidOperationException("submission callback");
            if (RefuseBegin) return false;
            if (DriftDuringBegin) Harness.LeaseCurrent = false;
            return Population.TryBeginDispatch(Ticket, FullAtSubmit ? 1 : 0, Time.realtimeSinceStartup);
        }
        internal void Observe(BotOwner bot)
        {
            Observers++; Harness.Events.Add("observer");
            Admitted = Population.CanAdmit(Ticket, Time.realtimeSinceStartup);
            if (Admitted) Population.Settle(Ticket);
        }
        internal void Finish(bool handed)
        { Finishes++; Handed = handed; Harness.Events.Add("finish"); Population.DispatchFinished(Ticket, handed); }
        internal int Start(bool noBegin = false)
            => BurstSpawnService.SpawnFactionBot(WildSpawnType.pmcUSEC, BotDifficulty.normal, Observe, Current,
                noBegin ? null : Begin, Finish, () => Population.Settle(Ticket), Ticket.Id);
        internal void Complete(float at = 154f)
        { Time.realtimeSinceStartup = at; BotCreationData.Pending.SetResult(Data); }
    }

    private static void Main()
    {
        var cold = new Attempt();
        Check(cold.Start() == 1 && cold.Begins == 0 && Harness.NativeCalls == 0 && Harness.RealPlans == 0,
            "submission and real placement never run while profile preparation is unresolved");
        Check(Harness.Events.IndexOf("probe-begin") >= 0 && Harness.Events.IndexOf("probe-begin") < Harness.Events.IndexOf("create")
            && Harness.Events.IndexOf("create") < Harness.Events.IndexOf("probe-sync") && !Harness.Events.Contains("probe-end"),
            "probe brackets Create: announced before it, closed after its synchronous part, ended after the await");
        cold.Complete();
        Check(Harness.Events.Contains("probe-end") && Harness.Events.IndexOf("probe-end") > Harness.Events.IndexOf("probe-sync"),
            "probe brackets Create: announced before it, closed after its synchronous part, ended after the await");
        Check(cold.Begins == 1 && cold.BeginAfterPreparation && cold.BeginAfterPlacement,
            "one-shot transition runs after actual await and fresh area placement");
        Check(cold.Admitted && cold.Observers == 1 && cold.Finishes == 1 && cold.Handed && Harness.NativeOwned,
            "synchronous native observer receives valid submission ownership before terminal notification");
        Check(Harness.Events.IndexOf("begin") < Harness.Events.IndexOf("native")
            && Harness.Events.IndexOf("observer") < Harness.Events.IndexOf("finish"),
            "production transition precedes native call and synchronous completion cannot resurrect debt");
        Check(cold.Population.OutstandingCount == 0 && cold.Data.Stops == 0 && Harness.LastLease.Disposed,
            "successful native dispatch settles only its own request and never StopSpawn cancels it");
        Check(Harness.Log.Any(line => line.Contains("BotCreationData.Create=154.000s"))
            && Harness.Log.Any(line => line.Contains("fresh plan=")),
            "production stage diagnostics distinguish native profile pools from placement");

        var warm = new Attempt();
        BotCreationData.Pending.SetResult(warm.Data);
        warm.Start();
        Check(warm.Admitted && warm.Finishes == 1 && warm.Begins == 1,
            "already-completed preparation preserves fully synchronous dispatch ordering");

        foreach (int failure in new[] { 0, 1, 2, 3 })
        {
            var denied = new Attempt { ThrowBegin = failure == 0, RefuseBegin = failure == 1,
                FullAtSubmit = failure == 2, DriftDuringBegin = failure == 3 };
            denied.Start(); denied.Complete();
            Check(Harness.NativeCalls == 0 && denied.Observers == 0 && denied.Finishes == 1 && !denied.Handed
                && denied.Data.Stops > 0 && Harness.LastLease.Disposed,
                "throwing refused full or stale submission cannot cross native dispatch");
        }
        var absent = new Attempt();
        Check(absent.Start(noBegin: true) == 0 && !Harness.Events.Contains("create"),
            "public faction preflight refuses missing submission ownership");
        var directMissing = new Attempt();
        BurstSpawnService.Direct(directMissing.Current, null, directMissing.Finish);
        directMissing.Complete();
        Check(Harness.NativeCalls == 0 && directMissing.Data.Stops > 0,
            "actual async dispatch also fails closed on a missing transition callback");

        foreach (int cancellation in new[] { 0, 1, 2 })
        {
            var cancelled = new Attempt(); cancelled.Start();
            if (cancellation == 0) cancelled.Population.Stop();
            if (cancellation == 1) Harness.LeaseCurrent = false;
            cancelled.Complete(cancellation == 2 ? 300f : 154f);
            Check(cancelled.Begins == 0 && Harness.NativeCalls == 0 && cancelled.Data.Stops > 0,
                "stopped stale or watchdog-expired preparation is discarded before placement and submission");
        }
        var blocked = new Attempt(); blocked.Start(); Harness.PlacementAvailable = false; blocked.Complete();
        Check(blocked.Begins == 0 && Harness.NativeCalls == 0 && blocked.Data.Stops > 0,
            "occupied or unavailable arrival marker never consumes native admission");

        var prefix = new Attempt(); Harness.RejectNative = true; prefix.Start(); prefix.Complete();
        Check(!prefix.Handed && prefix.Data.Stops > 0 && prefix.Population.OutstandingCount == 0,
            "proven prefix rejection cancels only undispatched creation data");
        var uncertain = new Attempt(); Harness.ThrowNative = true; uncertain.Start(); uncertain.Complete();
        Check(uncertain.Handed && uncertain.Data.Stops == 0 && uncertain.Population.OutstandingCount == 1,
            "throw after native handoff retains uncertain debt without StopSpawn cancellation");

        var delayed = new Attempt(); Harness.DelayArrival = true; delayed.Start(); delayed.Complete();
        Time.realtimeSinceStartup = 199f;
        Harness.Game.BotsController.BotSpawner.Arrival(Harness.Body);
        Check(delayed.Observers == 0 && Harness.Body.Retired && delayed.Data.Stops == 0,
            "expired native callback is individually retired without cancelling dispatched work");
        var duplicate = new Attempt(); duplicate.Start(); duplicate.Complete();
        Harness.Game.BotsController.BotSpawner.Arrival(Harness.Body);
        Check(duplicate.Observers == 1 && !Harness.Body.Retired,
            "duplicate callback for admitted exact body cannot kill the valid actor");
        CheckInfectedTerminalAdmission();
        CheckOwnedInfectedLifecycle();
        CheckTeamBoxDispatch();
        Console.WriteLine($"PASS: {_checks} extracted production burst preparation integration checks.");
        Console.WriteLine("ARENA_TDM_BURST_PREPARATION_CHECKS_PASSED");
    }

    private static void CheckTeamBoxDispatch()
    {
        foreach (int variant in Enumerable.Range(0, 7))
        {
            var attempt = new Attempt();
            ArenaTeamBoxRuntime.IsRequired = true;
            ArenaMode.Areas.ArenaAreaRuntime.HasTeamStarts = false;
            Harness.DelayArrival = true;
            if (variant == 0) Harness.PlacementAvailable = false;
            var started = attempt.Start();
            Check(Harness.Events.Contains("box-preflight"), "Equator faction preflight uses team box");
            if (variant == 0)
            {
                Check(started == 0 && !Harness.Events.Contains("create"), "unavailable team box never falls back before profile load");
                continue;
            }
            if (variant == 1) Harness.PlacementAvailable = false;
            if (variant == 2) attempt.RefuseBegin = true;
            if (variant == 3) Harness.ThrowNative = true;
            attempt.Complete();
            Check(Harness.Events.Contains("box-plan"), "Equator replans its own box after profile await");
            if (variant == 1 || variant == 2)
            {
                Check(Harness.NativeCalls == 0 && attempt.Data.Stops > 0
                    && (variant == 1 || ArenaTeamBoxRuntime.LastLease.Disposed),
                    "unavailable or refused box dispatch stops only undispatched data and releases its lease");
                continue;
            }
            Check(!ArenaTeamBoxRuntime.LastLease.Disposed && attempt.Data.Stops == 0,
                "native pending or uncertain team-box placement retains its reservation");
            if (variant == 3) continue;
            if (variant == 4) Harness.AcceptPlacement = false;
            if (variant == 5) Harness.LeaseCurrent = false;
            Harness.Game.BotsController.BotSpawner.Arrival(Harness.Body);
            Check(ArenaTeamBoxRuntime.LastLease.Disposed, "team-box callback releases exact reservation");
            Check(variant == 6 ? attempt.Observers == 1 && !Harness.Body.Retired
                : attempt.Observers == 0 && Harness.Body.Retired,
                "team-box arrival must pass live placement and raid checks before admission");
            if (variant == 6)
            {
                Harness.Game.BotsController.BotSpawner.Arrival(Harness.Body);
                Check(attempt.Observers == 1 && !Harness.Body.Retired,
                    "duplicate team-box callback cannot retire admitted body");
            }
        }
    }

    private static void CheckInfectedTerminalAdmission()
    {
        foreach(var role in new[]{WildSpawnType.infectedAssault,WildSpawnType.infectedPmc,WildSpawnType.infectedCivil,WildSpawnType.infectedLaborant})
        foreach(var difficulty in new[]{BotDifficulty.easy,BotDifficulty.normal,BotDifficulty.hard})
        {
            Harness.Reset();
            ArenaMatchService.Current=new ArenaMatch{Mode=new ZombieMode()};
            var data=new BotCreationData(); data.Profiles[0].Info.Settings.Role=role; Harness.Body.Role=role;
            int arrivals=0;
            Check(BurstSpawnService.SpawnInfected(role,difficulty,_=>arrivals++),
                "all generic slow fast and shooting pairs enter native preparation");
            BotCreationData.Pending.SetResult(data);
            Check(arrivals==1 && Harness.NativeCalls==1 && GetProfileDataParams.LastDifficulty==difficulty,
                "native creation receives exact slow fast or shooting difficulty");
        }
        foreach(var invalid in new[]{(WildSpawnType.infectedAssault,BotDifficulty.impossible),
            (WildSpawnType.infectedTagilla,BotDifficulty.easy),(WildSpawnType.pmcUSEC,BotDifficulty.easy)})
        {
            Harness.Reset(); ArenaMatchService.Current=new ArenaMatch{Mode=new ZombieMode()};
            Check(!BurstSpawnService.SpawnInfected(invalid.Item1,invalid.Item2,_=>{}) && !Harness.Events.Contains("create"),
                "native infected admission rejects unsupported difficulty boss and other faction");
        }
        foreach (bool afterDispatch in new[] { false, true })
        foreach (bool matchReplaced in new[] { false, true })
        {
            Harness.Reset(); Harness.DelayArrival = true;
            var mode = new ZombieMode();
            ArenaMatchService.Current = new ArenaMatch { Mode = mode };
            var data = new BotCreationData();
            data.Profiles[0].Info.Settings.Role = WildSpawnType.infectedAssault;
            Harness.Body.Role = WildSpawnType.infectedAssault;
            int arrivals = 0;
            Check(BurstSpawnService.SpawnInfected(WildSpawnType.infectedAssault, BotDifficulty.normal,
                _ => arrivals++), "live Zombie mode accepts infected preparation");
            if (afterDispatch)
            {
                BotCreationData.Pending.SetResult(data);
                Check(Harness.NativeCalls == 1 && BurstSpawnService.PendingScavReservations == 1,
                    "dispatched infected owns one outstanding reservation before delayed arrival");
            }
            if (matchReplaced) ArenaMatchService.Current = new ArenaMatch { Mode = new ZombieMode() };
            else mode.IsSpawnAdmissionOpen = false;
            if (afterDispatch)
            {
                Harness.Game.BotsController.BotSpawner.Arrival(Harness.Body);
                Check(arrivals == 0 && Harness.Body.Retired && Harness.AcceptedBodies == 0
                    && Harness.ReservationReleases == 1 && BurstSpawnService.PendingScavReservations == 0
                    && data.Stops == 0,
                    "terminal infected callback is retired before observer and releases its reservation");
            }
            else
            {
                BotCreationData.Pending.SetResult(data);
                Check(Harness.NativeCalls == 0 && arrivals == 0 && data.Stops == 1
                    && BurstSpawnService.PendingScavReservations == 0,
                    "terminal or replaced Zombie match discards awaited infected before native dispatch");
            }
        }

        Harness.Reset();
        var closed = new ZombieMode { IsSpawnAdmissionOpen = false };
        ArenaMatchService.Current = new ArenaMatch { Mode = closed };
        Check(!BurstSpawnService.SpawnInfected(WildSpawnType.infectedAssault, BotDifficulty.normal, _ => { })
            && !Harness.Events.Contains("create"), "terminal Zombie mode refuses fresh infected requests");

        // A surviving PFT squad keeps mode admission open after local death.
        // Its real policy is verified in ZombieTeamChecks; this boundary must
        // accept its delayed native body while that admission remains current.
        Harness.Reset(); Harness.DelayArrival = true;
        ArenaMatchService.Current = new ArenaMatch { Mode = new ZombieMode() };
        var activeData = new BotCreationData();
        activeData.Profiles[0].Info.Settings.Role = WildSpawnType.infectedCivil;
        Harness.Body.Role = WildSpawnType.infectedCivil;
        int accepted = 0;
        Check(BurstSpawnService.SpawnInfected(WildSpawnType.infectedCivil, BotDifficulty.hard,
            _ => accepted++), "live team wave retains infected admission");
        BotCreationData.Pending.SetResult(activeData);
        Harness.Game.BotsController.BotSpawner.Arrival(Harness.Body);
        Check(accepted == 1 && Harness.AcceptedBodies == 1 && !Harness.Body.Retired
            && BurstSpawnService.PendingScavReservations == 0 && activeData.Stops == 0,
            "current open Zombie wave accepts delayed infected and settles its reservation");
    }

    private static void CheckOwnedInfectedLifecycle()
    {
        foreach (int variant in Enumerable.Range(0, 11))
        {
            Harness.Reset(); Harness.DelayArrival = variant != 0;
            Harness.ThrowNative = variant == 2;
            ArenaMatchService.Current = new ArenaMatch { Mode = new ZombieMode() };
            var data = new BotCreationData(); data.Profiles[0].Info.Settings.Role = WildSpawnType.infectedAssault;
            Harness.Body.Role = WildSpawnType.infectedAssault;
            int begun = 0, arrived = 0, rejected = 0, finished = 0;
            bool current = true, handed = false;
            BurstSpawnService.SpawnInfected(WildSpawnType.infectedAssault, BotDifficulty.normal,
                _ => { arrived++; current = false; }, () => current,
                () => { begun++; return variant != 3; },
                value => { finished++; handed = value; }, () => rejected++);
            Check(begun == 0 && finished == 0 && Harness.NativeCalls == 0, "owned infected waits for real preparation");
            if (variant == 1) data.Profiles.Clear();
            if (variant == 10) data.Profiles[0].Info.Settings.Role = WildSpawnType.pmcUSEC;
            BotCreationData.Pending.SetResult(data);
            if (variant is 1 or 3 or 10)
            {
                Check(!handed && finished == 1 && arrived == 0 && Harness.NativeCalls == 0 && data.Stops > 0
                    && BurstSpawnService.PendingScavReservations == 0,
                    "owned infected known predispatch failure settles false and cancels only unsubmitted work");
                continue;
            }
            Check(handed && finished == 1 && begun == 1 && data.Stops == 0, "owned infected native handoff stays uncertain until callback even if call throws");
            if (variant == 2) { Check(arrived == 0, "native exception is not an arrival"); continue; }
            if (variant == 4) current = false;
            if (variant == 5) Harness.Body.Role = WildSpawnType.pmcUSEC;
            if (variant == 6) Harness.Body.GetPlayer.AIData.BotOwner = new BotOwner();
            if (variant == 7) Harness.Body.GetPlayer.ProfileId = "different";
            if (variant == 8) Harness.Body.Profile.Id = Harness.Body.GetPlayer.ProfileId = null;
            if (variant == 9) Harness.Body.HealthController = null;
            if (variant != 0) Harness.Game.BotsController.BotSpawner.Arrival(Harness.Body);
            if (variant is 4 or 5 or 6 or 7 or 8 or 9)
            {
                Check(arrived == 0 && rejected == 1 && Harness.Body.Retired && Harness.AcceptedBodies == 0,
                    "closed or malformed infected arrival is retired before hostility and observer");
                continue;
            }
            Check(arrived == 1 && !Harness.Body.Retired, "current owned infected reaches observer once");
            Harness.Game.BotsController.BotSpawner.Arrival(Harness.Body);
            Check(arrived == 1 && rejected == 0 && !Harness.Body.Retired, "same owned infected duplicate does not retire the admitted body");
            var extra = new BotOwner { Role = WildSpawnType.infectedAssault };
            Harness.Game.BotsController.BotSpawner.Arrival(extra);
            Check(arrived == 1 && rejected == 1 && extra.Retired && !Harness.Body.Retired,
                "different duplicate is retired and rejected without replacing valid infected");
        }
    }
}
