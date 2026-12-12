using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using ArenaMode.Areas;
using EFT;
using HarmonyLib;

namespace ArenaMode.Compat;

internal static partial class PitFireTeamAreaSpawns
{
    // Since 1.1.3 the old activation method is used only by PFT's debug path.
    // The saved spawn yields, creates a raw actor, then awaits registration.
    // A native finally owns its counter even if the actor never materializes.
    private sealed class SavedDispatch
    {
        internal PositionNote Position;
        internal CancellationTokenSource Cancellation;
        internal CancellationToken NativeToken;
        internal bool Entered, Published;
    }

    private static void ConfigureSavedFollowers(Harmony harmony, Type patch, Type boss, MethodInfo create)
    {
        var follower = patch.Assembly.GetType("pitTeam.Components.BotFollowerPlayer", true);
        var spawn = patch.GetMethod("SpawnSavedFollower", BindingFlags.NonPublic | BindingFlags.Static,
            null, new[] { typeof(BotsController), typeof(BotCreatorClient), typeof(BotCreationData),
                typeof(Profile), typeof(PositionNote), typeof(BotZone), boss, typeof(EPlayerSide), typeof(bool),
                typeof(Func<BotOwner, BotZone, BotsGroup>), typeof(Func<,>).MakeGenericType(typeof(BotOwner), follower),
                typeof(CancellationToken) }, null);
        if (spawn?.ReturnType != typeof(Task) || !spawn.IsPrivate
            || !spawn.GetParameters().Select(p => p.Name).SequenceEqual(new[] { "controller", "creator", "data",
                "profile", "position", "zone", "leader", "side", "nativeGroup", "getGroup", "attach", "cancellationToken" }))
            throw new MissingMethodException(patch.FullName, "SpawnSavedFollower");
        harmony.Patch(spawn,
            prefix: new HarmonyMethod(typeof(PitFireTeamAreaSpawns), nameof(SavedPrefix)) { priority = Priority.Last },
            postfix: new HarmonyMethod(typeof(PitFireTeamAreaSpawns), nameof(SavedPostfix)));
        harmony.Patch(create, prefix: new HarmonyMethod(typeof(PitFireTeamAreaSpawns), nameof(SavedCreatePrefix))
            { priority = Priority.Last });
    }

    private static bool SavedPrefix(bool __runOriginal, BotsController controller, BotCreatorClient creator,
        BotCreationData data, Profile profile, ref PositionNote position, ref BotZone zone, object leader,
        ref CancellationToken cancellationToken, ref Task __result, out Arrival __state)
    {
        __state = null;
        if (!__runOriginal || profile == null) return true;
        if (!PitFireTeamRoundLifecycle.BeginSavedFollower(controller, creator, data, profile, leader, out var round))
        {
            __result = Task.CompletedTask;
            return false;
        }
        bool runtime = round.CanBeCanceled;
        bool bounded = ArenaAreaRuntime.CurrentArea != null || ArenaAreaRuntime.ShouldBlockLoadingBotDispatch();
        if (!runtime && (!bounded || !PitFireTeamCompat.TeamArenaActive || PitFireTeamCompat.RoundTransitionActive
            || !PitFireTeamCompat.CanonicalCompanionProfilesByAccountId.TryGetValue(profile.AccountId ?? "", out var id)
            || id != profile.ProfileId)) return true;

        var raid = Capture();
        if (raid == null || !ReferenceEquals(controller, raid.Controller) || !ReferenceEquals(leader, raid.Boss)
            || !ReferenceEquals(creator?._game, raid.Game) || !ReferenceEquals(controller.BotSpawner?._botCreator, creator))
        {
            if (!runtime) return true;
            PitFireTeamRoundLifecycle.RejectBoundedActivation(profile, null, "saved follower lost the current leader or creator");
            __result = Task.CompletedTask;
            return false;
        }

        var saved = new SavedDispatch();
        var state = new Arrival { Raid = raid, Creator = creator, Spawner = controller.BotSpawner, Profile = profile,
            Runtime = runtime, Saved = saved };
        if (!Reserve(state, true, bounded, ref position, ref zone))
        {
            __result = Task.CompletedTask;
            return false;
        }

        saved.Position = position;
        saved.Cancellation = CancellationTokenSource.CreateLinkedTokenSource(round, cancellationToken);
        cancellationToken = saved.Cancellation.Token;
        __state = state;
        return true;
    }

    // Only the exact creator/Profile pair may take this dispatch after the
    // native yield. Preserve PFT's own linked token: it also signals failures
    // caught by PFT after the callback (including failed registration).
    private static bool SavedCreatePrefix(BotCreatorClient __instance, Profile profile, PositionNote bornInfo,
        ref Action<BotOwner> callback, CancellationToken cancellationToken, ref Task __result)
    {
        if (__instance == null || profile == null || !CreatorLedgers.TryGetValue(__instance, out var ledger)
            || !ledger.RawLeases.TryGetValue(profile, out var state) || state.Saved == null) return true;
        var saved = state.Saved;
        if (state.Revoked || state.Completed || saved.Entered || saved.Cancellation == null
            || saved.Cancellation.IsCancellationRequested || !cancellationToken.CanBeCanceled
            || cancellationToken.IsCancellationRequested || !ReferenceEquals(bornInfo, saved.Position)
            || !Current(state.Raid) || state.Placement?.IsCurrent == false || state.Spawner._inSpawnProcess <= 0
            || callback == null || (state.Runtime && !PitFireTeamRoundLifecycle.BindSavedFollower(profile, __instance, ref callback)))
        {
            Reject(state, null, "saved follower lost its raw creation lease");
            __result = Task.CompletedTask;
            return false;
        }
        saved.Entered = true;
        saved.NativeToken = cancellationToken;
        var original = callback;
        callback = owner =>
        {
            if (state.Completed && ReferenceEquals(state.Body, owner)) return;
            if (cancellationToken.IsCancellationRequested || !Accept(state, owner))
            {
                Reject(state, owner, "saved follower lost its placement before activation");
                return;
            }
            state.Body = owner;
            state.Completed = true;
            int before = state.Spawner._inSpawnProcess;
            original(owner);
            if (state.Spawner._inSpawnProcess != before - 1)
                throw new InvalidOperationException("PFT did not settle exactly one saved spawn.");
            saved.Published = true;
            state.Placement?.Dispose();
        };
        return true;
    }

    internal static bool TryGetInitialSpawnToken(LocalGame game, GameWorld world, Profile profile,
        out CancellationToken token)
    {
        token = default;
        foreach (var state in Arrivals)
        {
            if (state.Runtime || state.Saved?.Entered != true || state.Completed
                || !ReferenceEquals(state.Profile, profile) || !ReferenceEquals(state.Raid.Game, game)
                || !ReferenceEquals(state.Raid.World, world)) continue;
            token = state.Saved.NativeToken;
            return true;
        }
        return false;
    }

    private static void SavedPostfix(ref Task __result, Arrival __state)
    {
        if (__state != null) __result = ObserveSaved(__result, __state);
    }

    private static async Task ObserveSaved(Task task, Arrival state)
    {
        var saved = state.Saved;
        try
        {
            if (task != null) await task;
            if (task == null || !saved.Published || saved.NativeToken.IsCancellationRequested
                || saved.Cancellation.IsCancellationRequested || !Current(state.Raid))
                Reject(state, null, "saved follower did not complete native registration");
            else if (state.Runtime)
                PitFireTeamRoundLifecycle.CompleteSavedFollower(state.Profile, state.Body);
        }
        catch
        {
            Reject(state, null, "native saved spawn threw");
            throw;
        }
        finally
        {
            Arrivals.Remove(state);
            state.Placement?.Dispose();
            saved.Cancellation.Dispose();
            saved.Cancellation = null;
        }
    }
}
