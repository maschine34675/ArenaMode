using ArenaMode.Config;
using ArenaMode.Diagnostics;
using ArenaMode.Session;
using Comfort.Common;
using Diz.DependencyManager;
using Diz.Resources;
using EFT;
using EFT.InventoryLogic;
using EFT.UI;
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
/// Keeps the asset-bundle holds EFT itself forgets in an Arena raid and gives them back between raids (contract:
/// docs/reviews/RAID-BUNDLE-RELEASE-20261130.md). Two places drop a retained token (decompile-verified):
///
/// 1. <c>PlayerBody.SlotView.CreateItemAsync</c> (EFT/PlayerBody.cs:262-268) passes <c>item.GetAllBundleTokens()</c>
///    (EFT.InventoryLogic/ItemExtensions.cs:610, a plain Retain) into a wait and never keeps it. Every worn item of every
///    body therefore holds its bundles until the process ends; with twenty fresh bots per Arena match that is gigabytes.
/// 2. <c>ObjectsFactory.LoadBundlesAndCreatePools</c> (EFT/ObjectsFactory.cs:712-776) checks for an existing pool before
///    it awaits the retain. Two overlapping loads of one key both retain and <c>Pools.AddToken</c> overwrites the first
///    token (docs/TRAPS.md); only the second is released with the pool. The first is kept here only when the entry
///    really lost it: another mod may keep it and release the incoming one instead (EngineFixes 0.30 does), and then
///    the pool still owns it.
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
///
/// When: the holds are what makes later matches assemble faster (the models of earlier matches are still loaded), so
/// by default they are kept and only the oldest raid's are given back when the next raid would not leave enough memory
/// free (<see cref="RaidBundleReleasePolicy"/>, one raid per answer). For that the lowest free memory is noted while an
/// Arena raid is prepared, runs and is torn down, against the level in the menu before it. Nothing is given back, and a
/// release that has begun pauses, from the moment the game prepares a raid until that raid is over, Arena's or an
/// ordinary one: an unload is a hitch, and the raid being loaded is about to ask for much of it again. The memory
/// between raids is read only once the main menu is back, because until then the finished raid's scenes and unused
/// assets are still loaded. <see cref="RaidBundleReleaseMode.AfterEveryMatch"/> gives every raid's back as soon as its
/// world is gone.
/// </summary>
internal static class ArenaRaidBundleHolds
{
    /// <summary>When the follow-up line looks at what the released bundles came to.</summary>
    private const float FollowUpSeconds = 10f;

    /// <summary>How long the main menu has to be back before the memory is looked at: its own models load first.</summary>
    private const float MenuSettleSeconds = 5f;

    /// <summary>Between two looks at the memory between raids.</summary>
    private const float EvaluationSeconds = 10f;

    /// <summary>From the end of one raid's release to the next look: the freed memory shows up with a delay.</summary>
    private const float RecheckSeconds = 10f;

    /// <summary>Between two readings of the free memory while an Arena raid is prepared, runs and is torn down.</summary>
    private const float RaidSampleSeconds = 2f;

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
    private static float _nextEvaluationAt;
    private static float _menuSince = -1f;        // since when the main menu has been back; negative: it is not
    private static int _keptSeen;                 // kept raids at the last look: more means a raid just ended
    private static bool _raidJustEnded;
    private static bool _arenaRaidSeen;           // an Arena raid ended in this process: from then on the menu is looked at
    private static bool _warnedUnknown;
    private static RaidBundleReleaseReason _reason;   // why the oldest raid is to be released; Keep: nothing is asked
    private static string _reasonText;

    // What a raid takes: the last look between raids, the lowest readings since an Arena raid began to load, and the
    // needs of the last two raids that were measured.
    private static RaidBundleMemory _between = RaidBundleMemory.Unknown;
    private static bool _betweenKnown;
    private static RaidBundleMemory _lowest = RaidBundleMemory.Unknown;
    private static bool _sampling;
    private static float _nextSampleAt;
    private static RaidBundleNeed _need = RaidBundleNeed.Unmeasured, _needBefore = RaidBundleNeed.Unmeasured;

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

    private static RaidBundleReleaseMode Mode => Settings.RaidBundleRelease?.Value ?? RaidBundleReleaseMode.Off;

    private static bool Off => _failed || Mode == RaidBundleReleaseMode.Off || OffThread;

    private static bool ArenaRaid => ArenaSession.IsActive || ArenaSession.ArmedForNextRaid;

    // Nothing is kept outside an Arena raid: every other raid, the menu and the hideout pay these flag reads per worn-item
    // load and nothing else.
    private static bool Idle => Off || !ArenaRaid;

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
            if (_scope != null && !Idle && OwnerWorld(_scope) is { } world && IsArenaRaidWorld(world))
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
        if (view == null || token == null || Idle) return;
        try
        {
            _scopeSawToken = true;
            var world = OwnerWorld(view);
            if (world != null && IsArenaRaidWorld(world)) Ledger.Add(world, token, RaidBundleHoldSource.SlotView);
        }
        catch (Exception ex) { Fail(ex); }
    }

    /// <summary>Before a pool entry takes a token: the live one it holds now, which the game is about to overwrite.</summary>
    internal static BundleToken BeforePoolToken(ObjectsFactory.Pools pools, ResourceKey key, BundleToken token)
    {
        if (Idle || pools == null || token == null) return null;
        try
        {
            if (!pools.PoolsDictionary.TryGetValue(key, out var data)) return null;
            var replaced = data?.BundleToken;
            return replaced == null || replaced._released ? null : replaced;
        }
        catch (Exception ex) { Fail(ex); return null; }
    }

    /// <summary>
    /// After: that token is kept only when the entry lost it. The same token stored again, or a mod that keeps the
    /// existing token and releases the incoming one instead, leaves the pool its owner, and a token the pool owns
    /// is the pool's to release.
    /// </summary>
    internal static void AfterPoolToken(ObjectsFactory.Pools pools, ResourceKey key, BundleToken replaced)
    {
        if (replaced == null || Idle || pools == null) return;
        try
        {
            if (pools.PoolsDictionary.TryGetValue(key, out var data) && ReferenceEquals(data?.BundleToken, replaced)) return;
            var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
            if (world != null && IsArenaRaidWorld(world)) Ledger.Add(world, replaced, RaidBundleHoldSource.ReplacedPoolToken);
        }
        catch (Exception ex) { Fail(ex); }
    }

    /// <summary>Per frame, in and out of raids: holds are given back between raids only.</summary>
    internal static void Tick()
    {
        try
        {
            if (!ReferenceEquals(_world, null) && (UnityEngine.Object)_world == null) _world = null; // no hold on a dead world
            bool arena = ArenaRaid;
            // Before the first Arena raid of the process there is nothing to keep, to measure or to look at.
            if (Ledger.IsEmpty && !_arenaRaidSeen && !_sampling && !arena && _followUpAt < 0f) return;
            float now = Time.realtimeSinceStartup;
            bool quiet = Quiet();
            var mode = Mode;
            Sample(now, quiet, arena, mode);
            if (quiet) Evaluate(now, mode);
            else
            {
                _reason = RaidBundleReleaseReason.Keep; // a request the ledger had not taken ends with the quiet
                _menuSince = -1f;
            }

            if (!Ledger.IsEmpty)
            {
                var summary = Ledger.Tick(now, _reason != RaidBundleReleaseReason.Keep, !quiet, NoteReleased);
                if (Ledger.IsReleasing || summary != null) _reason = RaidBundleReleaseReason.Keep; // the request was taken
                if (summary != null)
                {
                    _keptSeen = Math.Min(_keptSeen, Ledger.KeptRaids); // or a raid that starts at once would end unnoticed
                    if (summary.Captured > 0) _nextEvaluationAt = now + RecheckSeconds;
                    Report(summary);
                }
            }

            if (_followUpAt >= 0f && now >= _followUpAt) FollowUp();
        }
        catch (Exception ex) { Fail(ex); }
    }

    // No raid is being prepared or running, Arena's or an ordinary one. The game sets its own flag before a raid loads
    // (TarkovApplication.GamePrepare, long before the raid's world is the singleton) and clears it when the raid ends
    // (OnGameEnd); the world checks cover what the flag does not (a world of ours not yet seen gone). The hideout's and
    // the menu's own worlds own no bundles and pools and do not count.
    private static bool Quiet()
    {
#pragma warning disable CS0618 // the game's own legacy flag, read only
        if (InGameStatus.InRaid) return false;
#pragma warning restore CS0618
        if (Ledger.HasLiveWorld) return false;
        var world = Singleton<GameWorld>.Instantiated ? Singleton<GameWorld>.Instance : null;
        return world == null || !_controlsBundles(world);
    }

    // The lowest free memory from the moment an Arena raid begins to load until the first look after it (Evaluate ends
    // it): the raid's peak is what the next raid has to fit into, and it lies well below the level between raids.
    private static void Sample(float now, bool quiet, bool arena, RaidBundleReleaseMode mode)
    {
        if (mode != RaidBundleReleaseMode.WhenMemoryIsTight)
        {
            _sampling = false;
            return;
        }

        if (!_sampling)
        {
            if (quiet || !arena) return;
            _sampling = true;
            _lowest = RaidBundleMemory.Unknown;
            _nextSampleAt = now;
        }

        if (now < _nextSampleAt) return;
        _nextSampleAt = now + RaidSampleSeconds;
        _lowest = RaidBundleMemory.Lowest(_lowest, ReadMemory());
    }

    // Looks at the memory between raids and asks the policy whether the oldest kept raid's holds are to be given back.
    // Only called while it is quiet.
    private static void Evaluate(float now, RaidBundleReleaseMode mode)
    {
        int kept = Ledger.KeptRaids;
        if (kept > _keptSeen)
        {
            _raidJustEnded = true;
            _arenaRaidSeen = true;
            _nextEvaluationAt = now;
        }

        _keptSeen = kept;
        if (!MonoBehaviourSingleton<MenuUI>.Instantiated) _menuSince = -1f;
        else if (_menuSince < 0f) _menuSince = now;
        if (_reason != RaidBundleReleaseReason.Keep || Ledger.IsReleasing || now < _nextEvaluationAt) return;
        if (mode != RaidBundleReleaseMode.WhenMemoryIsTight)
        {
            // No memory is read: AfterEveryMatch asks at once, Off never.
            if (kept == 0) return;
            _nextEvaluationAt = now + EvaluationSeconds;
            _reason = RaidBundleReleasePolicy.Decide(mode, RaidBundleMemory.Unknown, RaidBundleNeed.Unmeasured, 0f, 0f);
            _reasonText = RaidBundleReleasePolicy.Describe(_reason);
            _raidJustEnded = false;
            return;
        }

        // The memory is worth a look only once the menu is back: the game rebuilds it after it has unloaded the raid's
        // scenes and unused assets (TarkovApplication.ComebackToMainMenu); before that the finished raid still counts.
        if (_menuSince < 0f || now - _menuSince < MenuSettleSeconds) return;
        if (!_arenaRaidSeen) return; // no look before the first Arena raid has ended: that raid is not measured
        _nextEvaluationAt = now + EvaluationSeconds;
        var free = ReadMemory();
        if (_sampling)
        {
            // The raid that just ended, against the look before it. A start that never became a raid measures nothing.
            _sampling = false;
            if (_raidJustEnded && _betweenKnown)
            {
                _needBefore = _need;
                _need = RaidBundleReleasePolicy.Measure(_between, RaidBundleMemory.Lowest(_lowest, free));
            }
        }

        _between = free;
        _betweenKnown = true;
        if (kept == 0)
        {
            _raidJustEnded = false;
            return;
        }

        float freeRamGB = Settings.RaidBundleReleaseFreeRamGB?.Value ?? RaidBundleReleasePolicy.DefaultFreeRamGB;
        float freeVideoGB = Settings.RaidBundleReleaseFreeVideoGB?.Value ?? RaidBundleReleasePolicy.DefaultFreeVideoGB;
        var need = RaidBundleNeed.Largest(_need, _needBefore);
        _reason = RaidBundleReleasePolicy.Decide(mode, free, need, freeRamGB, freeVideoGB);
        _reasonText = RaidBundleReleasePolicy.Describe(_reason) + "; "
            + RaidBundleReleasePolicy.Describe(free, need, freeRamGB, freeVideoGB);
        if (_raidJustEnded && _reason == RaidBundleReleaseReason.Keep)
            Plugin.ModLogger.LogDebug($"Arena raid bundle holds: {Ledger.KeptHolds} holds of {kept} raids kept ({_reasonText})");
        if (_reason == RaidBundleReleaseReason.MemoryUnknown && !_warnedUnknown)
        {
            _warnedUnknown = true;
            Plugin.ModLogger.LogWarning("Arena raid bundle release: the memory could not be read; holds are given back after every raid.");
        }

        _raidJustEnded = false;
    }

    private static RaidBundleMemory ReadMemory()
    {
        SystemMemory.Read(out long ram, out long commit);
        long video = SystemInfo.graphicsMemorySize * 1024L * 1024L;
        return new(ram, commit, video > 0 ? Math.Max(0L, video - (long)Texture.currentTextureMemory) : -1L);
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

    // Only asked while an Arena raid is armed or active (Idle).
    private static bool IsArenaRaidWorld(GameWorld world)
    {
        if (ReferenceEquals(_world, world)) return true;
        if (!Singleton<GameWorld>.Instantiated || !ReferenceEquals(Singleton<GameWorld>.Instance, world)
            || !_controlsBundles(world)) return false;
        var game = Singleton<AbstractGame>.Instantiated ? Singleton<AbstractGame>.Instance : null;
        // Bodies are built during loading, before the raid is active: armed for exactly this map, confirmed by the server.
        bool loading = !ArenaSession.IsActive && ArenaServerClient.HasPendingArm
            && !string.IsNullOrEmpty(ArenaServerClient.PendingArmToken) && !string.IsNullOrEmpty(ArenaSession.ArmedMap)
            && string.Equals(ArenaSession.ArmedMap, world.LocationId, StringComparison.OrdinalIgnoreCase);
        if (!loading && !ArenaSession.IsExactActiveRaid(game, world)) return false;
        _world = world;
        Ledger.Track(world);
        return true;
    }

    // Only the follow-up measurement needs the released bundles; it runs in DeveloperMode alone.
    private static void OnReleased(BundleToken token)
    {
        if (!ArenaLog.DeveloperEnabled) return;
        _releasedNodes ??= new HashSet<Node<IEasyBundle>>();
        foreach (var node in token.Nodes) _releasedNodes.Add(node);
    }

    private static void Report(RaidBundleHoldSummary summary)
    {
        if (summary.Captured == 0)
            Plugin.ModLogger.LogDebug(
                $"Arena raid bundle holds: nothing was held for this raid (loads seen {summary.LoadsSeen}, tokens seen {summary.TokensSeen})");
        else
            Plugin.ModLogger.LogDebug(
                $"Arena raid bundle release: {summary.Released} of {summary.Captured} holds released in {summary.Seconds:0.0} s, " +
                $"kept {summary.KeptSeconds:0} s, {Ledger.KeptRaids} raids still kept; reason: {_reasonText} " +
                $"({summary.CapturedSlotViews} worn items, {summary.CapturedPoolTokens} replaced pool tokens; " +
                $"{summary.AlreadyReleased} already released, {summary.Abandoned} still loading and left, {summary.Failed} failed; " +
                $"loads seen {summary.LoadsSeen}, tokens seen {summary.TokensSeen})");
        if (summary.LoadsSeen > 0 && summary.TokensSeen == 0)
            Plugin.ModLogger.LogWarning("Arena raid bundle release: the game's bundle holds were not seen; bundles stay loaded as in the game itself.");
        _followUpAt = _releasedNodes == null ? -1f : Time.realtimeSinceStartup + FollowUpSeconds;
    }

    // Measurement only, DeveloperMode only: what still holds the released bundles. This is what tells a second leak from
    // a complete release; the numbers belong to the contract's native run.
    private static void FollowUp()
    {
        _followUpAt = -1f;
        var nodes = _releasedNodes;
        _releasedNodes = null;
        if (nodes == null) return;
        try
        {
            foreach (var line in ArenaRaidBundleHoldReport.Describe(nodes, ArenaLog.DeveloperEnabled, Ledger.VisitHeld))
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

        // The prefix only looks; the postfix runs whether the game stored the token or another mod's prefix did the
        // storing (or the keeping) itself, so the order of the two mods' patches does not matter.
        [PatchPrefix]
        internal static void Prefix(ObjectsFactory.Pools __instance, ResourceKey __0, BundleToken __1, out BundleToken __state)
            => __state = ArenaRaidBundleHolds.BeforePoolToken(__instance, __0, __1);

        [PatchPostfix]
        internal static void Postfix(ObjectsFactory.Pools __instance, ResourceKey __0, BundleToken __1, BundleToken __state)
            => ArenaRaidBundleHolds.AfterPoolToken(__instance, __0, __state);
    }
}
