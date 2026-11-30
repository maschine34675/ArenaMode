using ArenaMode.Config;
using ArenaMode.Diagnostics;
using ArenaMode.Session;
using Comfort.Common;
using Diz.DependencyManager;
using Diz.Resources;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using SPT.Reflection.Patching;
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using UnityEngine;

namespace ArenaMode.Performance;

using BundleToken = DependencyGraph<IEasyBundle>.Token;

/// <summary>
/// Releases, after an Arena raid, the asset-bundle holds EFT itself forgets in it (contract:
/// docs/reviews/RAID-BUNDLE-RELEASE-20261130.md). Two places drop a retained token (decompile-verified):
///
/// 1. <c>PlayerBody.SlotView.CreateItemAsync</c> (EFT/PlayerBody.cs:262-268) passes <c>item.GetAllBundleTokens()</c>
///    (EFT.InventoryLogic/ItemExtensions.cs:610, a plain Retain) into a wait and never keeps it. Every worn item of every
///    body therefore holds its bundles until the process ends; with twenty fresh bots per Arena match that is gigabytes.
/// 2. <c>ObjectsFactory.LoadBundlesAndCreatePools</c> (EFT/ObjectsFactory.cs:712-776) checks for an existing pool before
///    it awaits the retain. Two overlapping loads of one key both retain and <c>Pools.AddToken</c> overwrites the first
///    token (docs/TRAPS.md); only the second is released with the pool.
///
/// Tokens carry their own node list and reference counts are additive, so releasing exactly these tokens takes back
/// exactly these retains and cannot undercut a pool or any other holder. Nothing is released while the raid's world
/// lives: an unload is <c>AssetBundle.Unload(true)</c>, which destroys meshes and textures under a living model. The
/// world object is destroyed right after <c>GameWorld.Dispose</c> (TarkovApplication.cs:2686-2692), which is after
/// every body, corpse, loot item and temporary pool of the raid was cleaned up.
///
/// Scope: a body counts only when it is the body of a <c>Player</c> that belongs to the raid world, and the world only
/// when it is this Arena raid's (armed and loading this map, or the exact active raid) and owns bundles and pools. Menu,
/// hideout, icon and in-raid inventory models have no such player and are never touched; in an ordinary raid nothing
/// is tracked, captured or released. The release uses no hook: the tick sees the world object gone.
/// </summary>
internal static class ArenaRaidBundleHolds
{
    /// <summary>When the follow-up line looks at what the released bundles came to.</summary>
    private const float FollowUpSeconds = 10f;

    private static readonly RaidBundleHoldLedger<GameWorld, BundleToken> Ledger = new(
        world => (UnityEngine.Object)world == null,
        token => token.Finished,
        token => token._released,
        token => token.Release(),
        token => token.Nodes.Count);

    private static readonly Action<BundleToken> NoteReleased = OnReleased;

    private static AccessTools.FieldRef<GameWorld, bool> _controlsBundles;
    private static int _mainThread;
    private static bool _failed;
    private static GameWorld _world;              // the Arena raid world the holds are kept for
    private static PlayerBody.SlotView _scope;    // set only across the synchronous part of CreateItemAsync
    private static bool _scopeSawToken;
    private static HashSet<Node<IEasyBundle>> _releasedNodes;
    private static float _followUpAt = -1f;

    /// <summary>Enabled behind its own guard: a drifted signature costs this feature only.</summary>
    internal static void Enable()
    {
        try
        {
            _mainThread = Thread.CurrentThread.ManagedThreadId;
            _controlsBundles = AccessTools.FieldRefAccess<GameWorld, bool>("_controlBundlesAndPools");
            new ArenaRaidBundleHoldPatches.ArenaRaidBundleHoldLoadScopePatch().Enable();
            new ArenaRaidBundleHoldPatches.ArenaRaidBundleHoldWornItemPatch().Enable();
            new ArenaRaidBundleHoldPatches.ArenaRaidBundleHoldPoolTokenPatch().Enable();
        }
        catch (Exception ex)
        {
            _failed = true;
            Plugin.ModLogger.LogWarning($"Arena raid bundle release unavailable; bundles stay loaded as in the game itself: {ex.Message}");
        }
    }

    private static bool Off => _failed || Settings.ReleaseRaidBundles?.Value != true || OffThread;

    // The game loads models on the main thread; the scope below is a plain static and belongs to it alone.
    private static bool OffThread => Thread.CurrentThread.ManagedThreadId != _mainThread;

    internal static PlayerBody.SlotView EnterLoad(PlayerBody.SlotView view)
    {
        if (OffThread) return null;
        var outer = _scope;
        _scope = view;
        _scopeSawToken = false;
        return outer;
    }

    internal static void LeaveLoad(PlayerBody.SlotView outer)
    {
        if (OffThread) return;
        try
        {
            // Also latches the world when the token hook stayed silent, so that silence is reported at the raid's end.
            if (_scope != null && !Off && OwnerWorld(_scope) is { } world && IsArenaRaidWorld(world))
                Ledger.CountLoad(world, _scopeSawToken);
        }
        catch (Exception ex) { Fail(ex); }
        finally
        {
            _scope = outer;
            _scopeSawToken = false;
        }
    }

    internal static void OnSlotViewToken(BundleToken token)
    {
        var view = _scope;
        if (view == null || token == null || Off) return;
        try
        {
            _scopeSawToken = true;
            var world = OwnerWorld(view);
            if (world != null && IsArenaRaidWorld(world)) Ledger.Add(world, token, RaidBundleHoldSource.SlotView);
        }
        catch (Exception ex) { Fail(ex); }
    }

    internal static void OnPoolToken(ObjectsFactory.Pools pools, ResourceKey key, BundleToken token)
    {
        if (Off || pools == null || token == null) return;
        try
        {
            if (!pools.PoolsDictionary.TryGetValue(key, out var data)) return;
            var replaced = data?.BundleToken;
            if (replaced == null || ReferenceEquals(replaced, token) || replaced._released) return;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (world != null && IsArenaRaidWorld(world)) Ledger.Add(world, replaced, RaidBundleHoldSource.ReplacedPoolToken);
        }
        catch (Exception ex) { Fail(ex); }
    }

    /// <summary>Per frame, in and out of raids: the release happens after the raid, in the menu's loading screen.</summary>
    internal static void Tick()
    {
        try
        {
            if (!Ledger.IsEmpty)
            {
                var summary = Ledger.Tick(Time.realtimeSinceStartup, NoteReleased);
                if (summary != null) Report(summary);
            }

            if (_followUpAt >= 0f && Time.realtimeSinceStartup >= _followUpAt) FollowUp();
        }
        catch (Exception ex) { Fail(ex); }
    }

    // The player whose body this is, in the world that player belongs to. A menu or preview model has no player;
    // a destroyed body (a binding that outlived its raid) counts as none.
    private static GameWorld OwnerWorld(PlayerBody.SlotView view)
    {
        var body = view._playerBody;
        if (body == null) return null;
        var player = body.GetComponentInParent<Player>(includeInactive: true);
        return player != null && ReferenceEquals(player.PlayerBody, body) ? player.GameWorld : null;
    }

    private static bool IsArenaRaidWorld(GameWorld world)
    {
        // The latched world still has to be an Arena raid: a start the server turned down goes on as an ordinary raid.
        if (ReferenceEquals(_world, world)) return ArenaSession.IsActive || ArenaSession.ArmedForNextRaid;
        if (!Singleton<GameWorld>.Instantiated || !ReferenceEquals(Singleton<GameWorld>.Instance, world)
            || !_controlsBundles(world)) return false;
        var game = Singleton<AbstractGame>.Instantiated ? Singleton<AbstractGame>.Instance : null;
        // Bodies are built during loading, before the raid is active: armed for exactly this map, confirmed by the server.
        bool loading = !ArenaSession.IsActive && ArenaSession.ArmedForNextRaid && ArenaServerClient.HasPendingArm
            && !string.IsNullOrEmpty(ArenaServerClient.PendingArmToken) && !string.IsNullOrEmpty(ArenaSession.ArmedMap)
            && string.Equals(ArenaSession.ArmedMap, world.LocationId, StringComparison.OrdinalIgnoreCase);
        if (!loading && !ArenaSession.IsExactActiveRaid(game, world)) return false;
        _world = world;
        Ledger.Track(world);
        return true;
    }

    private static void OnReleased(BundleToken token)
    {
        _releasedNodes ??= new HashSet<Node<IEasyBundle>>();
        foreach (var node in token.Nodes) _releasedNodes.Add(node);
    }

    private static void Report(RaidBundleHoldSummary summary)
    {
        if ((UnityEngine.Object)_world == null) _world = null;
        Plugin.ModLogger.LogDebug(
            $"Arena raid bundle release: {summary.Released} of {summary.Captured} holds released in {summary.Seconds:0.0} s " +
            $"({summary.CapturedSlotViews} worn items, {summary.CapturedPoolTokens} replaced pool tokens; " +
            $"{summary.AlreadyReleased} already released, {summary.Abandoned} still loading and left, {summary.Failed} failed; " +
            $"{_releasedNodes?.Count ?? 0} bundles; loads seen {summary.LoadsSeen}, tokens seen {summary.TokensSeen})");
        if (summary.LoadsSeen > 0 && summary.TokensSeen == 0)
            Plugin.ModLogger.LogWarning("Arena raid bundle release: the game's bundle holds were not seen; bundles stay loaded as in the game itself.");
        _followUpAt = _releasedNodes == null ? -1f : Time.realtimeSinceStartup + FollowUpSeconds;
    }

    // Measurement only: what still holds the released bundles. This is what tells a second leak from a complete
    // release; the numbers belong to the contract's native run.
    private static void FollowUp()
    {
        _followUpAt = -1f;
        var nodes = _releasedNodes;
        _releasedNodes = null;
        if (nodes == null) return;
        try
        {
            foreach (var line in ArenaRaidBundleHoldReport.Describe(nodes, ArenaLog.DeveloperEnabled))
                Plugin.ModLogger.LogDebug($"Arena raid bundle release, {FollowUpSeconds:0} s later: {line}");
        }
        catch (Exception ex) { Fail(ex); }
    }

    // A failure here must never reach the game's model loading. Holds already kept are still released.
    private static void Fail(Exception ex)
    {
        if (_failed) return;
        _failed = true;
        Plugin.ModLogger.LogWarning($"Arena raid bundle release stopped capturing: {ex.Message}");
    }
}

/// <summary>The hooks; each body forwards to <see cref="ArenaRaidBundleHolds"/> and changes no argument or result.</summary>
internal static class ArenaRaidBundleHoldPatches
{
    internal sealed class ArenaRaidBundleHoldLoadScopePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.DeclaredMethod(typeof(PlayerBody.SlotView), nameof(PlayerBody.SlotView.CreateItemAsync),
                new[] { typeof(Item) });

        [PatchPrefix]
        internal static void Prefix(PlayerBody.SlotView __instance, out PlayerBody.SlotView __state)
            => __state = ArenaRaidBundleHolds.EnterLoad(__instance);

        [PatchFinalizer]
        internal static void Finalizer(PlayerBody.SlotView __state) => ArenaRaidBundleHolds.LeaveLoad(__state);
    }

    internal sealed class ArenaRaidBundleHoldWornItemPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.DeclaredMethod(typeof(ItemExtensions), nameof(ItemExtensions.GetAllBundleTokens),
                new[] { typeof(Item) });

        [PatchPostfix]
        internal static void Postfix(BundleToken __result) => ArenaRaidBundleHolds.OnSlotViewToken(__result);
    }

    internal sealed class ArenaRaidBundleHoldPoolTokenPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.DeclaredMethod(typeof(ObjectsFactory.Pools), nameof(ObjectsFactory.Pools.AddToken),
                new[] { typeof(ResourceKey), typeof(BundleToken) });

        [PatchPrefix]
        internal static void Prefix(ObjectsFactory.Pools __instance, ResourceKey __0, BundleToken __1)
            => ArenaRaidBundleHolds.OnPoolToken(__instance, __0, __1);
    }
}
