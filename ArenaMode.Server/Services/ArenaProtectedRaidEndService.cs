using System.Reflection;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services.Bot;
using SPTarkov.Server.Core.Services.Profile;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Models.Eft.Profile;
using ArenaMode.Server.Rewards;

namespace ArenaMode.Server.Services;

/// <summary>
/// Owns the complete protected native-end transaction. Arena deliberately does
/// not run SPT's ordinary post-raid merge, insurance, transfer, quest, health or
/// reward paths. It persists the already-restored pre-raid profile, resets the
/// two server intervals changed by local-start, clears raid caches and then
/// closes the token-bound session state. Identical HTTP retries share one Task.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class ArenaProtectedRaidEndService(
    SaveServer saveServer,
    BackupService backupService,
    BotLootCacheService botLootCacheService,
    MatchBotDetailsCacheService matchBotDetailsCacheService,
    RagfairConfig ragfairConfig,
    HideoutConfig hideoutConfig,
    ProfileActivityService profileActivity,
    ArenaSessionService sessions,
    ProfileSnapshotService snapshots,
    JsonUtil json,
    ISptLogger<ArenaProtectedRaidEndService> logger)
{
    private static readonly TimeSpan ProtectedEndTimeout = TimeSpan.FromMinutes(2);

    private sealed record PendingEnd(string NativeEndIdentity, Task Task);

    private readonly Dictionary<string, PendingEnd> _pending = new();
    private readonly Lock _lock = new();
    private readonly ArenaProfilePersistenceWindow _persistence = new(RewardReturnQuiescence.Updates);

    public Task GetOrStart(
        MongoId sessionId,
        string nativeEndIdentity)
    {
        string key = sessionId.ToString();
        lock (_lock)
        {
            if (_pending.TryGetValue(key, out PendingEnd? existing)
                && string.Equals(
                    existing.NativeEndIdentity,
                    nativeEndIdentity,
                    StringComparison.Ordinal)
                && !existing.Task.IsFaulted
                && !existing.Task.IsCanceled)
            {
                return existing.Task;
            }

            Task task = FinalizeAsync(sessionId, nativeEndIdentity);
            _pending[key] = new PendingEnd(nativeEndIdentity, task);
            return task;
        }
    }

    private async Task FinalizeAsync(
        MongoId sessionId,
        string nativeEndIdentity)
    {
        try
        {
            // The native end is already committed at this point. A client
            // disconnect may cancel only that caller's wait, never this shared
            // persistence transaction. Native SaveProfileAsync advances its
            // hash before writing: once begun, await it without aborting the
            // write. An exact retry continues waiting for the same Task.
            using var transactionTimeout = new CancellationTokenSource(
                ProtectedEndTimeout);
            await RestoreAndPersistAsync(sessionId, async () =>
            {
                // Background callbacks are drained before the actual swap,
                // including when the out-of-raid update interval is restored.
                ResetNonProfileLifecycle(sessionId);
                await SaveRestoredProfileAsync(sessionId, "raid-end", transactionTimeout.Token);
                await backupService.InitializeAsync(transactionTimeout.Token);

                if (!sessions.CompleteNativeEndFinalization(sessionId, nativeEndIdentity,
                        () => ArenaRewardLifecycle.Persisted(sessionId, nativeEndIdentity)))
                {
                    if (sessions.ClassifyLocalRaidEnd(sessionId, nativeEndIdentity)
                        != ArenaLocalRaidEndDisposition.CompletedArenaEndRetry)
                        throw new InvalidOperationException(
                            "Arena native-end transaction lost its exact session identity");
                }
                snapshots.CompleteRestoredPersistence(sessionId);
            }, transactionTimeout.Token);

            logger.Info(
                $"[ArenaMode] Protected Arena end completed for session {sessionId}; " +
                "ordinary post-raid processing was skipped; rewards are verified separately.");
        }
        catch (Exception ex)
        {
            // A pre-swap failure still owns its original snapshot. Restore
            // failure returns to the original exact end admission for retry.
            if (!snapshots.HasPendingPersistence(sessionId))
                sessions.AbortNativeEndFinalization(sessionId, nativeEndIdentity);
            // FinalizingEnd remains protected. EFT's identical native retry will
            // create a fresh task after this one faults and retry persistence.
            logger.Error(
                $"[ArenaMode] Protected Arena end failed and remains retryable: {ex}");
            throw;
        }
    }

    /// <summary>
    /// Undo the non-profile effects SPT may publish before a native start later
    /// faults. The token-bound failed-start route uses the same cleanup as a
    /// completed Arena end before it releases the protected session.
    /// </summary>
    public void ResetNonProfileLifecycle(MongoId sessionId)
    {
        botLootCacheService.ClearCache();
        matchBotDetailsCacheService.ClearCache();
        ragfairConfig.RunIntervalSeconds = ragfairConfig.RunIntervalValues.OutOfRaid;
        hideoutConfig.RunIntervalSeconds = hideoutConfig.RunIntervalValues.OutOfRaid;
        ClearInRaidFlag(profileActivity, sessionId);
    }

    // Since 4.1.7 the native start flags the profile as in a raid and the native end, which Arena replaces, clears it.
    // Only SPT's profile editor reads the flag: left set, it refuses to push edits to the running game. In memory only,
    // so a missing or failing method is no reason to fail a raid end. The referenced 4.1.0 package does not have it.
    private static readonly MethodInfo? SetInRaid = typeof(ProfileActivityService)
        .GetMethod("SetInRaid", BindingFlags.Public | BindingFlags.Instance, null, [typeof(MongoId), typeof(bool)], null);

    internal static void ClearInRaidFlag(ProfileActivityService activity, MongoId sessionId)
    {
        try { SetInRaid?.Invoke(activity, [sessionId, false]); }
        catch (Exception exception)
        {
            ArenaContext.Logger?.Debug($"[ArenaMode] SPT's in-raid flag was not cleared ({exception.GetType().Name}).");
        }
    }

    public async Task PersistRestoredProfileAfterFailedStartAsync(MongoId sessionId)
    {
        using var transactionTimeout = new CancellationTokenSource(
            ProtectedEndTimeout);
        await RestoreAndPersistAsync(sessionId, async () =>
        {
            ResetNonProfileLifecycle(sessionId);
            await SaveRestoredProfileAsync(sessionId, "failed-start", transactionTimeout.Token);
            ArenaRewardLifecycle.Persisted(sessionId, string.Empty, recoveryOnly: true);
            snapshots.CompleteRestoredPersistence(sessionId);
        }, transactionTimeout.Token);
    }

    private Task RestoreAndPersistAsync(MongoId sessionId, Func<Task> persist, CancellationToken ct)
    {
        if (!RewardReturnQuiescence.Enabled)
            throw new InvalidOperationException("Arena background profile protection is unavailable");
        return _persistence.RunAsync(sessionId.ToString(), () => snapshots.HasPendingPersistence(sessionId),
            () => snapshots.RestoreSnapshot(sessionId), persist, ct);
    }

    private Task SaveRestoredProfileAsync(MongoId sessionId, string operation, CancellationToken ct)
        => SaveAndConfirmRestoredAsync(snapshots, sessionId, token => saveServer.SaveProfileAsync(sessionId, token),
            profile => json.Serialize(profile) ?? throw new InvalidOperationException("Could not serialize restored profile."),
            () => ReadPersistedProfile(sessionId), ct, m => logger.Warning(m), operation);

    internal static async Task SaveAndConfirmRestoredAsync(ProfileSnapshotService snapshots, MongoId sessionId,
        Func<CancellationToken, Task> save, Func<SptProfile, string> serialize, Func<string> readDisk, CancellationToken ct,
        Action<string>? warning = null, string operation = "raid-end")
    {
        if (!snapshots.HasPendingPersistence(sessionId))
            throw new InvalidOperationException("Arena restored-profile persistence witness is unavailable");
        await Routers.ArenaRewardReturnListener.SaveWithoutAborting(save, ct);
        // Native save can skip after caching a hash for a prior failed write.
        // This must gate native-end completion even with rewards disabled.
        // A refusal here used to leave only the exception text. The diagnostics name, in fixed words, whether
        // the readback failed on the strict comparison or on a profile-write pipeline (raid-end / failed-start).
        var diagnostics = new SessionSaveDiagnostics();
        try { snapshots.RequireRestoredPersistence(sessionId, readDisk(), serialize, diagnostics); }
        catch (RewardDataException exception) when (exception.Message == "return-profile-save-not-confirmed")
        {
            if (warning is not null) diagnostics.WarnNotConfirmed(warning, operation);
            throw;
        }
    }

    private static string ReadPersistedProfile(MongoId sessionId)
    {
        var root = RewardStartupFiles.Canonical(Directory.GetCurrentDirectory());
        var id = sessionId.ToString();
        if (!RewardIdentity.IsHex(id, 24)) throw new RewardDataException("invalid-profile-id");
        var path = Path.Combine(root, "user", "profiles", id + ".json");
        RewardStartupFiles.RequireLocalPath(root, path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is <= 0 or > 64 * 1024 * 1024) throw new RewardDataException("profile-too-large");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
