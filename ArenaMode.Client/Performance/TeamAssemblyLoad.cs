using ArenaMode.Config;
using ArenaMode.Modes;
using ArenaMode.Session;
using Comfort.Common;
using EFT;
using HarmonyLib;
using System;
using UnityEngine;

namespace ArenaMode.Performance;

/// <summary>
/// How the teams of a Team Deathmatch or Domination match load while they assemble (2026-12-11), and two
/// settings that change it for that window only. The bundle limit ships lifted to 8; the step budget is a
/// developer measurement and ships off. At a bundle limit of 1 and a step budget of 0 this writes nothing and
/// only leaves one Debug line per assembly.
///
/// Why. Once a raid has started the game lets ONE asset bundle load at a time in the whole process
/// (<c>BundleLock.MaxConcurrentOperations = 1</c>; in the loading screen the same loader runs unlimited). A bot's
/// load requests all of its bundles at once and then waits for them one after another, each a chain of steps that
/// cost a frame apiece, so at the limit of 1 an assembly waits on that queue. Measured on one host (Fort 10v10
/// Team Deathmatch): at 1 the window stood behind the lock for 82 to 86 % of its length, and at 8 or more an
/// assembly took about a quarter of the time it takes at 1; what bounds the rest is not separated (see the
/// review's native run). Nothing
/// in the game relies on the 1 for correctness: dependency order comes from the dependency graph, which starts a
/// bundle only once what it depends on is loaded, and the lock is a bare counter.
///
/// The window is the assembly only (<see cref="TeamDeathmatchMode.IsAssemblingTeams"/>): damage and scoring are
/// off, the start booths are closed, nobody fights. It is read from the match every frame and has no latch of its
/// own, so a countdown, a native stop, the raid's end and a session reset all close it by themselves. Replacement
/// bots of a live match load under the game's own limit as before.
///
/// Diagnostics/TeamAssemblyBundleLoads lifts the limit for the window and hands it back
/// (<see cref="TeamAssemblyLoadPolicy"/> holds the three rules that keep the game the owner of the number).
/// Lowering it again never touches a load in flight: bundles that hold a slot finish, new ones wait.
///
/// Diagnostics/TeamAssemblyStepBudget replaces the load boost's step budget for the window (read by
/// <see cref="ArenaMode.Bots.BotLoadBoost"/>). It exists to measure the idea "the frame rate does not matter while
/// the teams assemble". Measured: ten times the budget is slower and a quarter is no faster. A waiting step
/// re-queues itself, so the scheduler spins on it until the budget is spent, and every wait that costs a frame
/// then costs a frame of that length. It acts only while the load boost holds the scheduler's force mode (not
/// with the boost off, inside its delay, after its budget guard tripped, or under the game's own force mode);
/// the summary line says for how much of the window that was and at which budget.
///
/// Fails open: an application object or a lock that cannot be read means the game keeps its value; the summary
/// then says so. After any failure nothing more is lifted in that raid, and a limit still held is handed back.
/// </summary>
internal static class TeamAssemblyLoad
{
    // The field is protected on the generic base and the client compiles against the game's own assembly.
    private static readonly AccessTools.FieldRef<ClientApplication<IEftSession>, Diz.Resources.BundleLock> LockField = ResolveLockField();

    private static TeamAssemblyLoadPolicy.State _state;
    private static TeamAssemblyLoadPolicy.Window _window;
    private static bool _windowOpen;

    /// <summary>Something threw in this raid: nothing more is lifted until the session boundary.</summary>
    private static bool _failed;

    /// <summary>
    /// The scheduler step budget the open window asks for; 0 while no window is open or the setting is off. Read by
    /// the load boost, which owns the scheduler's force mode.
    /// </summary>
    internal static float StepBudget
        => _windowOpen ? TeamAssemblyLoadPolicy.WantedStepBudget(true, Settings.TeamAssemblyStepBudget.Value) : 0f;

    /// <summary>Every frame. Outside an armed Arena raid this is two compares.</summary>
    internal static void Tick()
    {
        try
        {
            bool assembling = ArenaSession.IsActive
                && ArenaMatchService.Current?.Mode is TeamDeathmatchMode team && team.IsAssemblingTeams;
            if (!assembling && !_windowOpen && !_state.Held) return;

            var gate = ReadLock();
            Drive(gate, assembling && !_failed);

            if (assembling)
            {
                if (!_windowOpen)
                {
                    _windowOpen = true;
                    _window = default;
                }

                _window.Sample(Time.unscaledDeltaTime, BotLoadInFlight(), gate != null,
                    gate?._counter ?? 0, gate?.MaxConcurrentOperations ?? 0, ArenaMode.Bots.BotLoadBoost.AppliedBudget);
            }
            else if (_windowOpen)
            {
                Close(gate, "assembly ended");
            }
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
    }

    /// <summary>Session boundary: hand the limit back if it is still this service's, and forget the window.</summary>
    internal static void Reset()
    {
        Release("session reset");
        _failed = false;
    }

    /// <summary>Plugin teardown: the limit is a process-wide number the game owns.</summary>
    internal static void Shutdown() => Release("plugin shutdown");

    private static void Release(string why)
    {
        try
        {
            if (!_windowOpen && !_state.Held) return;
            var gate = ReadLock();
            Drive(gate, false);
            if (_windowOpen) Close(gate, why);
        }
        catch (Exception ex)
        {
            Fail(ex);
        }
        finally
        {
            // A hold that could not be handed back here is forgotten, never retried against a later raid's lock.
            _state = default;
            _windowOpen = false;
        }
    }

    private static void Drive(Diz.Resources.BundleLock gate, bool assembling)
    {
        if (gate == null) return;
        int before = gate.MaxConcurrentOperations;
        int wanted = TeamAssemblyLoadPolicy.Wanted(assembling, Settings.TeamAssemblyBundleLoads.Value);
        if (!TeamAssemblyLoadPolicy.Step(ref _state, wanted, before, out int write)) return;
        gate.MaxConcurrentOperations = write;
        Plugin.ModLogger.LogDebug(FormattableString.Invariant(
            $"Team assembly loading: bundle limit {before} -> {write} ({gate._counter} in flight)."));
    }

    private static void Close(Diz.Resources.BundleLock gate, string why)
    {
        _windowOpen = false;
        Plugin.ModLogger.LogDebug(TeamAssemblyLoadPolicy.Summary(_window, why,
            Settings.TeamAssemblyBundleLoads.Value, Settings.TeamAssemblyStepBudget.Value,
            Settings.BotLoadBoostAsyncPriority.Value.ToString(), gate?._counter ?? -1));
    }

    /// <summary>The bot creator's own counter, bumped around every profile's bundle-and-pool load (as the load boost reads it).</summary>
    private static bool BotLoadInFlight()
    {
        if (!Singleton<IBotGame>.Instantiated) return false;
        var creator = Singleton<IBotGame>.Instance?.BotsController?.BotSpawner?._botCreator;
        return creator != null && creator.BundlesLoading > 0;
    }

    private static Diz.Resources.BundleLock ReadLock()
    {
        if (LockField == null || !Singleton<ClientApplication<IEftSession>>.Instantiated) return null;
        var application = Singleton<ClientApplication<IEftSession>>.Instance;
        return application == null ? null : LockField(application);
    }

    private static AccessTools.FieldRef<ClientApplication<IEftSession>, Diz.Resources.BundleLock> ResolveLockField()
    {
        try
        {
            return AccessTools.FieldRefAccess<ClientApplication<IEftSession>, Diz.Resources.BundleLock>("BundleLock");
        }
        catch (Exception)
        {
            // Reported by the first window's summary ("bundle limit not readable"); nothing is written without it.
            return null;
        }
    }

    /// <summary>
    /// One warning per raid. From then on nothing more is lifted in this raid, and a limit this service still holds
    /// is handed back: here, and again in every frame in which the failure repeats (the game resets the number
    /// itself when the raid is left).
    /// </summary>
    private static void Fail(Exception ex)
    {
        if (!_failed)
        {
            _failed = true;
            Plugin.ModLogger.LogWarning($"Team assembly loading failed; nothing more is lifted in this raid: {ex.Message}");
        }

        if (!_state.Held) return;
        try
        {
            Drive(ReadLock(), false);
        }
        catch (Exception)
        {
            // Nothing else to try from here; the hold is forgotten at the session boundary.
        }
    }
}
