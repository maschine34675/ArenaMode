using ArenaMode.Session;
using EFT;
using HarmonyLib;
using SPT.Reflection.Patching;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using UnityEngine;

namespace ArenaMode.Bots;

/// <summary>
/// Measurement probe for the Team Deathmatch / Domination assembly (2026-11-29, owner-approved; contract in
/// docs/reviews/TDM-ASSEMBLY-SPEED-20261129.md). It changes no behaviour: it writes one Debug line per team-bot
/// <c>BotCreationData.Create</c> and one per faction when the assembly ends, so a run can be read without a script.
///
/// What the game does for ArenaMode's call (decompile-verified, ../_decompiled): the call site passes
/// <c>spawner._botCreator</c>, which is a <c>BotCreatorClient</c> (EFT/LocalGame.cs:163-171), not a
/// <c>BotProfileClient</c>. <c>BotCreationData.Create</c> (BotCreationData.cs:64-95) only takes
/// <c>FillCreationDataWithProfiles</c> for a <c>BotProfileClient</c>; for any other creator it loops <c>count</c> times over
/// <c>botCreator.GenerateProfile</c>. <c>BotCreatorClient.GenerateProfile</c> (BotCreatorClient.cs:211-218) awaits
/// <c>_creatorProfile.CreateProfile</c>, and <c>BotProfileClient.CreateProfile</c> (BotProfileClient.cs:162-210) is the
/// real path: <c>GetNewProfile(data, withDelete)</c> (ABotProfileCreator.cs:164-171, not overridden by the profile
/// client) draws from the pool and returns null on a miss; a miss awaits <c>_backEndSession.LoadBots</c> and then calls
/// <c>data.ChooseProfile</c> again; both paths then call <c>ObjectsFactory.LoadBundlesAndCreatePools</c> with the
/// profile's prefab keys (ObjectsFactory.cs:778). <c>FillCreationDataWithProfiles</c> and <c>BotCreationData.AddProfiles</c>
/// are never reached on this path, so hooks on them would never bind.
///
/// Attribution without AsyncLocal (its flow through Unity's Mono sync context is not trusted): ArenaMode's own call
/// site announces the request (<see cref="Begin"/>) immediately before it calls Create, and the synchronous part of Create
/// reaches the <c>CreateProfile</c> prefix (count is 1 on that path), which binds the request to that exact
/// <c>BotCreationData</c> object. After that every phase mark is keyed by the object. The <c>GetNewProfile</c> postfix
/// tells pool hit (profile) from miss (null). On a miss the second <c>ChooseProfile</c>, which runs in the LoadBots
/// continuation, is the end of the backend round trip; it is followed synchronously by the bundle call, which therefore
/// belongs to the data object that just chose its profile (the hand-off owner is only set for a non-null result of a
/// recorded miss, so no stale owner survives). A pool hit reaches the bundle call inside the synchronous part, where the
/// ambient binding still names the request. The end of Create is observed at the call site's own await, so no EFT
/// task is wrapped, replaced or continued: timing is not changed.
///
/// Cost outside an armed Arena raid: every hook starts with the <c>ArenaSession.IsActive</c> gate and then one null
/// check of two static slots; the slots are only filled by <see cref="Begin"/>, which only the explicit-faction
/// preparation of an armed raid calls. No per-frame allocation (<see cref="SampleFrame"/> reads two floats and
/// compares). Hooks are logged at Debug only (gameplay data, owner's rule).
///
/// Known limits, on purpose: the "prefab keys not yet loaded" count is not read (ObjectsFactory keeps its loaded
/// paths in a value-keyed dictionary, a linear scan per key on the main thread inside a loading frame); the backend
/// part includes the time the continuation waited for its frame; two Creates of the same faction never overlap
/// (single flight), a new <see cref="Begin"/> for a faction replaces any stale record.
/// </summary>
internal static class TeamPreparationProbe
{
    private sealed class Record
    {
        internal int RequestId;
        internal bool Usec;
        internal float StartedAt, BackendEndAt = -1f, BundleAt = -1f, MaxFrameMs = -1f;
        internal int StartFrame, PrefabKeys = -1;
        internal int BoostEngagementsAtStart;
        internal bool BoostHeldAtStart;
        internal BotCreationData Data;
        internal bool Missed;   // the pool had no profile: a LoadBots round trip follows
    }

    private static readonly Record[] Slots = new Record[2];
    private static readonly TeamPreparationFactionStats[] Stats = { new(), new() };
    private static Record _binding;       // set only across the synchronous part of Create
    private static Record _bundleOwner;   // the record whose second ChooseProfile just returned
    private static int _bundleOwnerFrame; // the frame it returned in; the hand-off is valid in that frame only
    private static bool _loggedFailure;

    private static bool Armed => Slots[0] != null || Slots[1] != null;

    /// <summary>Per raid: forget unfinished records and the sums of the previous assembly.</summary>
    internal static void Reset()
    {
        Slots[0] = Slots[1] = null;
        _binding = _bundleOwner = null;
        Stats[0] = new TeamPreparationFactionStats();
        Stats[1] = new TeamPreparationFactionStats();
        _loggedFailure = false;
    }

    /// <summary>Called by the burst service immediately before <c>BotCreationData.Create</c> of a team-bot request.</summary>
    internal static void Begin(int requestId, WildSpawnType role)
    {
        try
        {
            if (!ArenaSession.IsActive || requestId <= 0) return;
            bool usec = role == WildSpawnType.pmcUSEC;
            var record = new Record
            {
                RequestId = requestId, Usec = usec, StartedAt = Time.realtimeSinceStartup,
                StartFrame = Time.frameCount, BoostEngagementsAtStart = BotLoadBoost.Engagements,
                BoostHeldAtStart = BotLoadBoost.Holding,
            };
            Slots[usec ? 0 : 1] = record;
            _binding = record;
        }
        catch (Exception ex) { Fail(ex); }
    }

    /// <summary>Called right after <c>Create</c> returned its task: its synchronous part is over.</summary>
    internal static void SyncReturned() => _binding = null;

    /// <summary>Called after the await of <c>Create</c>; logs the request and adds it to the faction's sums.</summary>
    internal static void End(int requestId, WildSpawnType role)
    {
        try
        {
            _binding = null;
            _bundleOwner = null;
            int slot = role == WildSpawnType.pmcUSEC ? 0 : 1;
            var record = Slots[slot];
            if (record == null || record.RequestId != requestId) return;
            Slots[slot] = null;
            float now = Time.realtimeSinceStartup;
            bool bound = record.Data != null;
            bool backendSeen = record.BackendEndAt >= 0f;
            var sample = new TeamPreparationSample
            {
                CreateSeconds = now - record.StartedAt,
                BackendSeconds = backendSeen ? record.BackendEndAt - record.StartedAt : null,
                PoolHit = bound && !record.Missed,
                BundleSeconds = record.BundleAt >= 0f ? now - record.BundleAt : null,
                PrefabKeys = record.PrefabKeys,
                Frames = Time.frameCount - record.StartFrame,
                MaxFrameMs = record.MaxFrameMs,
                BoostActive = record.BoostHeldAtStart || BotLoadBoost.Engagements != record.BoostEngagementsAtStart,
            };
            string faction = record.Usec ? "USEC" : "BEAR";
            Stats[slot].Add(sample);
            Plugin.ModLogger.LogDebug(TeamPreparationProbePolicy.DescribeCreate(requestId, faction, sample));
        }
        catch (Exception ex) { Fail(ex); }
    }

    /// <summary>The assembly ended: one summary line per faction, then start a fresh sum.</summary>
    internal static void LogAssemblySummary()
    {
        try
        {
            Plugin.ModLogger.LogDebug(TeamPreparationProbePolicy.DescribeSummary("USEC", Stats[0]));
            Plugin.ModLogger.LogDebug(TeamPreparationProbePolicy.DescribeSummary("BEAR", Stats[1]));
            Stats[0] = new TeamPreparationFactionStats();
            Stats[1] = new TeamPreparationFactionStats();
        }
        catch (Exception ex) { Fail(ex); }
    }

    /// <summary>Per frame from <c>BotLoadBoost.Tick</c>: the longest frame while a Create is in flight.</summary>
    internal static void SampleFrame()
    {
        if (!Armed) return;
        float ms = Time.unscaledDeltaTime * 1000f;
        var usec = Slots[0];
        if (usec != null && ms > usec.MaxFrameMs) usec.MaxFrameMs = ms;
        var bear = Slots[1];
        if (bear != null && ms > bear.MaxFrameMs) bear.MaxFrameMs = ms;
    }

    private static Record Find(BotCreationData data)
    {
        var usec = Slots[0];
        if (usec != null && ReferenceEquals(usec.Data, data)) return usec;
        var bear = Slots[1];
        return bear != null && ReferenceEquals(bear.Data, data) ? bear : null;
    }

    private static void Fail(Exception ex)
    {
        if (_loggedFailure) return;
        _loggedFailure = true;
        Plugin.ModLogger.LogWarning($"Arena team preparation probe skipped (no behaviour change): {ex.Message}");
    }

    /// <summary>Enabled behind its own guard: a drifted signature must cost the probe only.</summary>
    internal static void EnablePatches()
    {
        try
        {
            new ArenaPreparationProbePatches.ArenaPreparationProbeCreateProfilePatch().Enable();
            new ArenaPreparationProbePatches.ArenaPreparationProbeNewProfilePatch().Enable();
            new ArenaPreparationProbePatches.ArenaPreparationProbeChooseProfilePatch().Enable();
            new ArenaPreparationProbePatches.ArenaPreparationProbeBundlePatch().Enable();
        }
        catch (Exception ex)
        {
            Plugin.ModLogger.LogWarning($"Arena team preparation probe unavailable; assembly runs unmeasured: {ex.Message}");
        }
    }

    // The hook bodies; the patch classes below only gate and forward. Each body catches its own failure: a probe
    // error must never reach EFT's bot creation.
    internal static void OnCreateProfile(BotCreationData data)
    {
        try
        {
            var record = _binding;
            if (record != null && record.Data == null) record.Data = data;
        }
        catch (Exception ex) { Fail(ex); }
    }

    internal static void OnNewProfile(BotCreationData data, Profile result)
    {
        try
        {
            var record = Find(data);
            if (record != null && result == null) record.Missed = true;
        }
        catch (Exception ex) { Fail(ex); }
    }

    internal static void OnProfileChosen(BotCreationData data, Profile result)
    {
        try
        {
            if (result == null) return;
            var record = Find(data);
            if (record == null || !record.Missed || record.BackendEndAt >= 0f) return;
            record.BackendEndAt = Time.realtimeSinceStartup;
            _bundleOwner = record;
            _bundleOwnerFrame = Time.frameCount;
        }
        catch (Exception ex) { Fail(ex); }
    }

    internal static void OnBundleLoad(int keys)
    {
        try
        {
            // The hand-off is synchronous (ChooseProfile, then the bundle call in the same continuation), so an owner
            // from another frame is stale: CreateProfile returned early (cancellation) and never reached the bundles.
            var owner = _bundleOwner != null && _bundleOwnerFrame == Time.frameCount ? _bundleOwner : null;
            var record = owner ?? _binding;
            _bundleOwner = null;
            if (record == null || record.Data == null || record.BundleAt >= 0f) return;
            record.BundleAt = Time.realtimeSinceStartup;
            record.PrefabKeys = keys;
        }
        catch (Exception ex) { Fail(ex); }
    }

    internal static MethodBase BundleTarget()
        => typeof(ObjectsFactory).GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Single(method => method.Name == "LoadBundlesAndCreatePools"
                && method.GetParameters().Length == 6
                && method.GetParameters()[0].ParameterType == typeof(ObjectsFactory.PoolsCategory));

    internal static bool Gate() => ArenaSession.IsActive && Armed;
}

/// <summary>
/// The four hooks (decompile-verified targets, see <see cref="TeamPreparationProbe"/>). Harmony ids follow the naming
/// rule (Arena + stem + class), so the nested classes carry their full names.
/// </summary>
internal static class ArenaPreparationProbePatches
{
    internal sealed class ArenaPreparationProbeCreateProfilePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(BotProfileClient), nameof(BotProfileClient.CreateProfile),
                new[] { typeof(BotCreationData), typeof(CancellationToken), typeof(bool) });

        [PatchPrefix]
        internal static void Prefix(BotCreationData __0)
        {
            if (TeamPreparationProbe.Gate()) TeamPreparationProbe.OnCreateProfile(__0);
        }
    }

    internal sealed class ArenaPreparationProbeNewProfilePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.DeclaredMethod(typeof(ABotProfileCreator), nameof(ABotProfileCreator.GetNewProfile),
                new[] { typeof(BotCreationData), typeof(bool) });

        [PatchPostfix]
        internal static void Postfix(BotCreationData __0, Profile __result)
        {
            if (TeamPreparationProbe.Gate()) TeamPreparationProbe.OnNewProfile(__0, __result);
        }
    }

    internal sealed class ArenaPreparationProbeChooseProfilePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod()
            => AccessTools.Method(typeof(BotCreationData), nameof(BotCreationData.ChooseProfile),
                new[] { typeof(List<Profile>), typeof(bool) });

        [PatchPostfix]
        internal static void Postfix(BotCreationData __instance, Profile __result)
        {
            if (TeamPreparationProbe.Gate()) TeamPreparationProbe.OnProfileChosen(__instance, __result);
        }
    }

    internal sealed class ArenaPreparationProbeBundlePatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() => TeamPreparationProbe.BundleTarget();

        [PatchPrefix]
        internal static void Prefix(ICollection<ResourceKey> __2)
        {
            if (TeamPreparationProbe.Gate()) TeamPreparationProbe.OnBundleLoad(__2?.Count ?? -1);
        }
    }
}
