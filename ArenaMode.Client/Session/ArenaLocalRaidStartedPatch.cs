using ArenaMode.Config;
using ArenaMode.Modes;
using EFT;
using JsonType;
using Redeploy.Core.Compat;
using SPT.Reflection.Patching;
using System.Reflection;
using System;
using System.Threading.Tasks;

namespace ArenaMode.Session;

/// <summary>
/// Announces the arena raid to the server BEFORE the client's /client/match/local/start
/// request goes out — the server must snapshot the profile and arm the per-raid flag
/// ahead of StartLocalRaidAsync. The HTTP call is synchronous, guaranteeing order.
/// </summary>
internal sealed class ArenaLocalRaidStartedPatch : ModulePatch
{
    public static void EnablePatch() => new ArenaLocalRaidStartedPatch().Enable();

    protected override MethodBase GetTargetMethod()
    {
        return typeof(EftClientBackendSession).GetMethod(nameof(EftClientBackendSession.LocalRaidStarted));
    }

    [PatchPrefix]
    private static bool Prefix(EftClientBackendSession __instance, LocalRaidSettings settings, ref Task<LocalSettings> __result)
    {
        // Every call that is not the settle wait's own marked second pass starts a new negotiation and
        // ends any wait still running for an older one (ArenaPostRaidSettleWait).
        bool settlePass = ArenaPostRaidSettleWait.ConsumeOnePass(settings);
        if (!settlePass)
            ArenaPostRaidSettleWait.Supersede();
        var arenaRequested = ArenaMenuSelection.IsSelected;
        var protectionRequired = arenaRequested || ArenaServerClient.HasPendingArm
            || ArenaServerClient.HasPendingEnd
            || ArenaServerClient.HasOrdinaryLifecycle
            || ArenaServerClient.NeedsInitialReconciliation;
        try
        {
            if (!ArenaServerClient.ReconcileInitialState())
                throw new InvalidOperationException("Arena could not confirm the server's previous raid state. Please retry when the server is reachable.");

            if (!ArenaServerClient.ReconcileOrdinaryLifecycleForNewRaid())
            {
                throw new InvalidOperationException(
                    "A previous ordinary raid still owns its exact start/end transaction.");
            }

            // A surviving armed flag means the previously announced raid never
            // reached OnGameStarted (aborted load) — this is a NEW negotiation.
            // Clearing here (before any gate) keeps a stale factory arming from
            // arena-izing an unrelated raid (wrong map, or a scav run).
            ArenaSession.ClearArmed("new raid negotiation started");
            // Defensive only: every path that clears the arming discards the
            // loading-screen preload with it, and a preload only ever exists
            // while armed. This is a second line for the day a path is added
            // that does not, and a no-op on every other.
            Kits.KitBundlePreloader.DiscardRaidStart("new raid negotiation started");

            if (ArenaServerClient.HasPendingEnd
                && !ArenaServerClient.PostRaidEnd(recoverWithoutNativeEnd: true))
            {
                // A raid that reached the game but whose exact confirmation was
                // rejected still has HasPendingArm. Its native end may also have
                // failed; the unconfirmed failed-start route is the only safe
                // fallback and uses the same exact token.
                if (!ArenaServerClient.HasPendingArm
                    || !ArenaServerClient.PostRaidCancel(startFailed: true))
                {
                    throw new InvalidOperationException(
                        "A previous Arena end is still being persisted. Please retry when the server confirms completion.");
                }
            }

            if (ArenaServerClient.HasPendingArm
                && !ArenaServerClient.PostRaidCancel(startFailed: true))
                throw new InvalidOperationException("A previous Arena start could not be cancelled on the server. Please retry when the server is reachable.");

            if (!arenaRequested)
            {
                // Plugin registers PitFireTeamCompat.Clear here without adding
                // an optional-mod type dependency to this safety-critical hook.
                ArenaMenuSelection.ClearCompatibilityState("ordinary raid negotiation");
                ArenaServerClient.BindOrdinaryNativeStartIdentity(settings);
                return true;
            }

            if (FikaCompatCheck.IsFikaLoaded)
                throw new InvalidOperationException("Arena is unavailable with Fika.");

            var compatibilityRejection = ArenaMenuSelection.CompatibilityRejection;
            if (!string.IsNullOrEmpty(compatibilityRejection))
                throw new InvalidOperationException(compatibilityRejection);

            if (!ArenaServerClient.RefreshAvailability())
                throw new InvalidOperationException("Arena server mod is unavailable.");

            // PitFireTeam's post-raid window of the previous Arena raid is still running: the server would
            // refuse this start and EFT would show its blocking error dialog. Nothing is armed or pending
            // here (Plan checks it), so hold the start back for the remaining time and run this whole path
            // once more afterwards. The server's refusal stays the fallback of that second pass.
            var settleWait = ArenaPostRaidSettleWait.Plan(ArenaServerClient.PostRaidSettleRemainingMs, settlePass,
                ArenaServerClient.HasPendingArm, ArenaSession.ArmedForNextRaid, ArenaServerClient.HasOrdinaryLifecycle);
            if (settleWait.HasValue)
            {
                int epoch = ArenaPostRaidSettleWait.CurrentEpoch;
                Plugin.ModLogger.LogDebug(
                    $"Arena start waits {settleWait.Value.TotalSeconds:0.#} s for PitFireTeam's post-raid window to end.");
                __result = ArenaPostRaidSettleWait.WaitThenStartAsync(settleWait.Value,
                    () => SettleWaitAborted(epoch), settings,
                    () => __instance.LocalRaidStarted(settings),
                    () => SettleWaitCancelled(epoch));
                return false;
            }

            // BEFORE the announcement, not after. The server shapes the raid's
            // location clone from the mode it is told — Tactical needs a silent
            // map — so announcing first would have run the new mode on a clone
            // built for the old one.
            Config.SettingsSync.SyncNow();

            // Recheck after remote settings sync and refresh: a server-side map
            // can have been disabled while the map screen was open.
            if (!ArenaClientConfig.Refresh())
                throw new InvalidOperationException("Arena could not refresh the server's current map configuration.");

            // This evaluates the live native/PitFireTeam identity sets once,
            // validates the final EFT request and freezes that exact decision.
            // It must precede PostRaidStart: no unauthenticated roster may ever
            // reach the server's profile-protection arm.
            if (!ArenaMenuSelection.TryValidateAndFreezeRequest(settings, out var selectionFailure))
                throw new InvalidOperationException(selectionFailure);

            // Freeze one mode for both sides of the load boundary. F12 remains
            // available while EFT loads, but changing it after this point must
            // not make the client create a different mode than the protected
            // location clone the server just armed.
            var requestedMode = Settings.SelectedGameModeId;
            // The difficulty step is read exactly once here, after the settings sync, and travels to the
            // server and into ArenaSession.MarkArmed as this value. A later F12 or F9 edit selects the
            // next raid and changes neither the AI level nor the server's gear band of this one.
            var requestedDifficulty = Settings.DifficultyStep.Value;
            // Read once before the native asynchronous load. A later F12 edit
            // selects the next match, never a different side halfway through loading.
            string requestedTeamSide = Settings.TeamDeathmatchSide?.Value;
            string requestedProfileId = __instance.Profile?.Id;
            EPlayerSide? requestedNativeSide = __instance.Profile?.Info?.Side;
            if (Shared.ArenaPopulationPolicy.IsIndependentTeam(requestedMode)
                && ((requestedNativeSide != EPlayerSide.Usec && requestedNativeSide != EPlayerSide.Bear)
                    || !ArenaTeamSideSelection.TryResolveChoice(requestedTeamSide,
                        requestedNativeSide == EPlayerSide.Usec, out _)))
                throw new InvalidOperationException("The Team DM side or local PMC faction is unavailable.");
            if (Shared.ArenaTeamBoxCatalog.Applies(settings.location, requestedMode)
                && !Bots.ArenaTeamBoxRuntime.IsReady)
                throw new InvalidOperationException("Team DM box placement is unavailable; restart after updating the client.");
            var deathmatch = requestedMode == ArenaModeCatalog.DeathmatchId ? Settings.FreezeDeathmatchRules() : null;
            var hostility = deathmatch == null ? null : (deathmatch.FreeForAll
                ? Shared.DeathmatchSelection.FreeForAll : Shared.DeathmatchSelection.AllVsPlayer);
            var areaId = Shared.ArenaAreaCatalog.NormalizeId(Settings.TeamDeathmatchArea.Value);
            if (!Shared.ArenaAreaCatalog.TryResolve(areaId, settings.location, requestedMode,
                    ArenaMenuSelection.CompatibilityTeamArenaActive, out var area, out var areaFailure))
                throw new InvalidOperationException(areaFailure);
            if (area != null && (!Areas.ArenaAreaNavigationPatches.IsReady || !Areas.ArenaAreaLoadPatch.IsReady
                || !Areas.ArenaAreaSpawnPointsPatch.IsReady))
                throw new InvalidOperationException("Arena area protection is unavailable; restart after updating the client.");
            if (!Shared.ArenaAreaCatalog.TryResolveTeamSize(area, requestedMode,
                    ArenaMenuSelection.CompatibilityTeamArenaActive,
                    area?.TeamStarts != null && Shared.ArenaPopulationPolicy.IsIndependentTeam(requestedMode)
                    ? Settings.AreaTeamSize?.Value : null, out var areaTeamSize, out var sizeFailure))
                throw new InvalidOperationException(sizeFailure);
            if (area?.TeamStarts != null && !Areas.ArenaAreaInitialSpawnPatch.IsReady)
                throw new InvalidOperationException("Arena initial area placement is unavailable; restart after updating the client.");
            if (ArenaMenuSelection.CompatibilityTeamArenaActive
                && !Compat.PitFireTeamSelectionPolicy.SupportsMode(requestedMode))
            {
                throw new InvalidOperationException(
                    "PitFireTeam companions require Tactical or Zombies Arena at raid start.");
            }

            // The mode the player actually picked, not a literal. The server
            // only logs it, which is precisely why it has to be true: a status
            // line reading "mode=endless" over a Gun Game raid is a false clue
            // left behind for whoever reads the log next.
            // CompatibilityTeamArenaActive queries PitFireTeamCompat.TeamArenaActive;
            // at this point it reflects the roster frozen just above.
            int? participants = Shared.ArenaParticipantPolicy.IsSelectable(requestedMode, area != null,
                ArenaMenuSelection.CompatibilityTeamArenaActive)
                ? Config.ArenaParticipantSettings.Get(settings.location, requestedMode) : (int?)null;
            if (participants.HasValue && Shared.ArenaParticipantPolicy.IsSolo(requestedMode)
                && !Bots.ArenaBotSpawnPatches.SoloPopulationReady)
                throw new InvalidOperationException("Arena participant spawn protection is unavailable; restart after updating the client.");
            if (!ArenaServerClient.PostRaidStart(settings.location, requestedMode, out var armFailure,
                    ArenaMenuSelection.CompatibilityTeamArenaActive, areaId, areaTeamSize == 0 ? (int?)null : areaTeamSize,
                    hostility, participants, requestedDifficulty))
                throw new InvalidOperationException(armFailure);

            if (!ArenaServerClient.BindNativeStartIdentity(settings))
                throw new InvalidOperationException(
                    "Arena could not bind the native local-start request to its exact arm token.");

            ArenaSession.MarkArmed(settings.location, requestedMode, deathmatch,
                participants, ArenaServerClient.PendingParticipantBosses, requestedTeamSide,
                requestedProfileId, requestedNativeSide, requestedDifficulty);
            Compat.ArenaTarkovaColaCompat.PrepareRaid(__instance.Profile.Id, requestedMode, ArenaSession.ArmEpoch);
            Areas.ArenaAreaRuntime.Arm(area, ArenaServerClient.PendingArmToken, areaTeamSize);

            // Fetch catalog now (loading screen) instead of inside a gameplay frame.
            Kits.KitCatalog.Preload();
            return true;
        }
        catch (Exception ex)
        {
            Plugin.ModLogger.LogError($"Arena raid-start hook failed: {ex}");
            if (!protectionRequired)
                return true;

            ArenaSession.ClearArmed("arena negotiation failed");
            ArenaMenuSelection.ClearCompatibilityState("arena negotiation failed");
            // Also cancel after an ambiguous HTTP failure: the server may have
            // taken a snapshot even though its acknowledgement never arrived.
            if (ArenaServerClient.HasPendingArm)
                ArenaServerClient.PostRaidCancel(startFailed: true);
            // GamePrepare already set this flag before asking LocalRaidStarted.
            // The error path reloads the profile but never reaches OnGameEnd,
            // the only vanilla reset of this legacy flag.
#pragma warning disable CS0618
            InGameStatus.InRaid = false;
#pragma warning restore CS0618
            __result = Task.FromException<LocalSettings>(new InvalidOperationException(
                // EFT's PreloaderUI appends every inner exception's message. Keep the cause
                // intact for its UI and logs, but do not also repeat it in this wrapper.
                "Arena start cancelled to protect your profile.", ex));
            return false;
        }
    }

    // The wait ends without starting anything when a newer negotiation began, the Arena selection ended or
    // the loading screen's raid flag is gone (GamePrepare set it before LocalRaidStarted; OnGameEnd and the
    // refusal path reset it). EFT passes no cancellation token into LocalGameCreate, so these are the
    // only signals there are.
    private static bool SettleWaitAborted(int epoch)
    {
#pragma warning disable CS0618
        return !ArenaPostRaidSettleWait.IsCurrent(epoch) || !ArenaMenuSelection.IsSelected || !InGameStatus.InRaid;
#pragma warning restore CS0618
    }

    // Same end state as the refusal above, except that a wait superseded by a newer negotiation touches
    // nothing: that negotiation owns the flag, the compatibility state and any arm now. The waiter itself
    // never armed anything, so there is no server arm to cancel.
    private static Exception SettleWaitCancelled(int epoch)
    {
        if (ArenaPostRaidSettleWait.IsCurrent(epoch))
        {
            ArenaMenuSelection.ClearCompatibilityState("arena start wait ended");
#pragma warning disable CS0618
            InGameStatus.InRaid = false;
#pragma warning restore CS0618
        }

        Plugin.ModLogger.LogWarning("Arena start wait ended without starting: the loading screen or the selection is gone.");
        // A faulted task like every other start failure (EFT's handler treats any exception alike); the
        // cancellation stays visible as the cause.
        return new InvalidOperationException(
            "Arena start cancelled while waiting for PitFireTeam to finish saving the previous raid.",
            new OperationCanceledException());
    }

    [PatchPostfix]
    private static void Postfix(EftClientBackendSession __instance, LocalRaidSettings settings, ref Task<LocalSettings> __result)
    {
        if (ArenaSession.ArmedForNextRaid || ArenaServerClient.HasPendingArm)
            __result = ObserveLocalStart(__result, __instance, settings);
        else if (ArenaServerClient.HasOrdinaryLifecycle)
            __result = ObserveOrdinaryLocalStart(__result);
    }

    private static async Task<LocalSettings> ObserveOrdinaryLocalStart(
        Task<LocalSettings> original)
    {
        try
        {
            var result = await original;
            if (!ArenaServerClient.BindOrdinaryNativeEndIdentity(result))
            {
                throw new InvalidOperationException(
                    "The ordinary local-start response did not carry SPT's exact server identity.");
            }

            return result;
        }
        catch
        {
            ArenaServerClient.PostOrdinaryStartRecovery();
            throw;
        }
    }

    private static async Task<LocalSettings> ObserveLocalStart(Task<LocalSettings> original, EftClientBackendSession session,
        LocalRaidSettings settings)
    {
        int armEpoch = ArenaSession.ArmEpoch;
        string armToken = ArenaServerClient.PendingArmToken;
        bool OwnsStart() => ArenaSession.ArmedForNextRaid && ArenaSession.ArmEpoch == armEpoch
            && ArenaServerClient.HasPendingArm && !string.IsNullOrEmpty(armToken)
            && string.Equals(armToken, ArenaServerClient.PendingArmToken, StringComparison.Ordinal);
        try
        {
            // Harmony receives an already-dispatched native HTTP task. Even a
            // synchronous capture failure must drain it before cancelling its
            // server arm, otherwise SPT's retries continue after cancellation.
            Kits.TacticalTeamKitEntry.Request kitRequest = null;
            Exception captureFailure = null;
            try { kitRequest = Kits.TacticalTeamKitEntry.CaptureRequest(session.Profile, settings?.location); }
            catch (Exception ex) { captureFailure = ex; }
            var result = await original;
            if (!OwnsStart())
                throw new InvalidOperationException("This Arena loading request no longer owns the protected start.");
            if (!ArenaServerClient.BindNativeEndIdentity(result))
                throw new InvalidOperationException(
                    "Arena could not bind the native local-end request to its exact arm token.");
            if (captureFailure != null)
                throw new InvalidOperationException("Arena could not capture its protected entry kit request.", captureFailure);

            // Await before returning to LocalGameCreate: PFT must bind the very
            // first PMC body, already wearing its selected kit. Own-gear/team
            // Zombies never enter this mutation, and companions are untouched.
            await Kits.TacticalTeamKitEntry.IssueAsync(kitRequest, () => session.Profile);

            // The raid's kit bundles, while the loading screen still has the
            // loader to itself. This is the earliest point where the arena is
            // armed AND the map's GameWorld exists with its raid pools: the
            // player-prefab preload before LocalRaidStarted runs before arming,
            // and OnGameStarted is the first second of the raid. Never allowed
            // to fail the start — a preload that could not begin is a slower
            // first second, not a lost raid, and the catch below would cancel
            // the raid on the server.
            try
            {
                Kits.KitBundlePreloader.BeginRaidStart();
            }
            catch (Exception ex)
            {
                Plugin.ModLogger.LogWarning($"Arena: the loading-screen kit preload could not start: {ex.Message}");
            }

            return result;
        }
        catch
        {
            // The server prefix may already have consumed Armed → InRaid even
            // though StartLocalRaidAsync later faulted. The matching token and
            // unconfirmed flag let the server restore only this failed attempt;
            // a genuinely running raid cannot be cancelled by this path.
            if (OwnsStart())
            {
                ArenaSession.ClearArmed("local raid start failed");
                ArenaMenuSelection.ClearCompatibilityState("local raid start failed");
                if (ArenaServerClient.HasPendingArm)
                    ArenaServerClient.PostRaidCancel(startFailed: true);
#pragma warning disable CS0618
                InGameStatus.InRaid = false;
#pragma warning restore CS0618
            }
            throw;
        }
    }
}
