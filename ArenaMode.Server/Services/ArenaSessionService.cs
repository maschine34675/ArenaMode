using ArenaMode.Shared;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Utils;

namespace ArenaMode.Server.Services;

public enum ArenaSessionState
{
    Idle,
    Preparing,
    Armed,
    InRaid,
    FinalizingEnd,
    RecoveringStartFailure,
}

public enum ArenaLocalRaidStartDisposition
{
    ArenaStarted,
    Ordinary,
    DuplicateArenaStart,
    ProtectedTransitionInProgress,
    RejectedArenaStart,
}

public enum ArenaLocalRaidEndDisposition
{
    Ordinary,
    FirstArenaEnd,
    FinalizingArenaEndRetry,
    CompletedArenaEndRetry,
    RejectedProtectedEnd,
}

/// <summary>
/// Per-session arena state machine: Idle → Preparing (protected team snapshot in
/// progress) → Armed → InRaid → Idle. A failed local-start can briefly enter
/// RecoveringStartFailure while the original profile is restored. Armed expires
/// after a TTL so an abandoned matchmaking request cannot live forever.
/// </summary>
[Injectable(InjectionType.Singleton)]
public class ArenaSessionService
{
    private sealed class SessionEntry
    {
        public ArenaSessionState State;
        public string? Map;
        public string? Mode;
        public string? DeathmatchHostility;
        public int? Participants;
        /// <summary>Frozen at arm like <see cref="Participants"/>; a request without the field is Maximum.</summary>
        public ArenaDifficultyStep Difficulty;
        public bool ParticipantBosses;
        public string AreaId = ArenaAreaCatalog.FullMapId;
        public int AreaTeamSize;
        public DateTime ArmedAtUtc;
        public DateTime InRaidAtUtc;
        public bool ProtectPitFireTeam;
        // PFT 1.0 also reports karma/insurance in solo raids. Keep persistence
        // ownership separate from the companion roster and own-gear rules.
        public bool ProtectExternalPersistence;
        public string? ArmToken;
        public bool ClientRaidStarted;
        public string? NativeStartIdentity;
        public bool NativeStartTaskSettled;
        public string? NativeEndIdentity;
        public string? LastCompletedArmToken;
        public DateTime NativeEndCompletedAtUtc;
        public bool LocationMutationReady;
        public string? LocationMutationFailure;
        public object? LocationClone;
        public string? KitsJson;
        public string? LadderJson;
        public string? LadderPoolJson;
        public int LadderRungs;
        /// <summary>
        /// Solo Tactical: the round the client last reported, 1 until a report arrives. Round 1 is
        /// the default on purpose: the raid-start bot preload and the pool prewarm run before the
        /// first report and exist to feed round 1. Reset where a raid STARTS
        /// (<see cref="ProcessLocalRaidStart"/>), never where a running raid resumes.
        /// </summary>
        public int TacticalRound = 1;
        /// <summary>Order of the Tactical reports: a report is applied only with a higher number than this one.</summary>
        public int TacticalReportSeq;
    }

    private readonly Dictionary<string, SessionEntry> _sessions = new();
    private readonly Dictionary<string, Dictionary<string, DateTime>> _completedNativeEnds = new();
    private readonly Lock _lock = new();
    private readonly PitFireTeamPersistenceGuard _pitFireTeamGuard;
    private readonly Func<bool> _externalPersistenceInstalled;
    private readonly ISptLogger<ArenaSessionService> logger;

    public ArenaSessionService(ISptLogger<ArenaSessionService> logger)
        : this(logger, new PitFireTeamPersistenceGuard())
    {
    }

    internal ArenaSessionService(
        ISptLogger<ArenaSessionService> logger,
        PitFireTeamPersistenceGuard pitFireTeamGuard,
        Func<bool>? externalPersistenceInstalled = null)
    {
        this.logger = logger;
        _pitFireTeamGuard = pitFireTeamGuard;
        _externalPersistenceInstalled = externalPersistenceInstalled
            ?? (() => Patches.PitFireTeamDynamicPersistencePatches.IsInstalled);
    }

    public string Arm(
        MongoId sessionId,
        string map,
        string? mode,
        bool protectPitFireTeam = false,
        string? armToken = null,
        string? areaId = null,
        int? areaTeamSize = null,
        string? deathmatchHostility = null,
        int? participants = null,
        string? difficulty = null)
    {
        if (!DeathmatchSelection.TryResolve(mode, deathmatchHostility, out var frozenHostility, out var hostilityFailure))
            throw new ArgumentException(hostilityFailure, nameof(deathmatchHostility));
        if (!ArenaDifficultyPolicy.TryParse(difficulty, out var frozenDifficulty))
            throw new ArgumentException("Unknown difficulty step", nameof(difficulty));
        if (!ArenaAreaCatalog.TryResolve(areaId!, map, mode!, protectPitFireTeam, out var area, out var areaFailure)
            || !ArenaAreaCatalog.TryResolveTeamSize(area, mode, protectPitFireTeam, areaTeamSize, out int selectedSize, out areaFailure))
            throw new ArgumentException(areaFailure, nameof(areaId));
        if (!ArenaParticipantPolicy.TryResolve(map, mode!, area != null, protectPitFireTeam,
                participants, out var selectedParticipants, out var participantFailure))
            throw new ArgumentException(participantFailure, nameof(participants));
        string key = sessionId.ToString();
        string token = string.IsNullOrWhiteSpace(armToken)
            ? Guid.NewGuid().ToString("N")
            : armToken;
        lock (_lock)
        {
            _sessions[key] = new SessionEntry
            {
                State = ArenaSessionState.Armed,
                Map = map.ToLowerInvariant(),
                Mode = mode,
                DeathmatchHostility = frozenHostility,
                Participants = selectedParticipants,
                Difficulty = frozenDifficulty,
                ParticipantBosses = FreezeParticipantBosses(map, mode, selectedParticipants),
                AreaId = ArenaAreaCatalog.NormalizeId(areaId!),
                AreaTeamSize = selectedSize,
                ArmedAtUtc = DateTime.UtcNow,
                ProtectPitFireTeam = protectPitFireTeam,
                ProtectExternalPersistence = protectPitFireTeam || _externalPersistenceInstalled(),
                ArmToken = token,
                ClientRaidStarted = false,
                LocationMutationReady = false,
                LocationMutationFailure = null,
            };

            if (_sessions[key].ProtectExternalPersistence)
            {
                _pitFireTeamGuard.BeginArmed(
                    key,
                    ArmedProtectionTtl());
            }
            // A bounded finalization guard from the previous protected team raid
            // may still be suppressing delayed PFT work. A new solo Arena arm has
            // no reason to cut that window short; it expires independently.
        }

        logger.Debug(
            $"[ArenaMode] Armed for session {sessionId}: map={map}, mode={mode}, " +
            $"pitFireTeamProtection={protectPitFireTeam}, area={ArenaAreaCatalog.NormalizeId(areaId!)}, areaTeamSize={selectedSize}");
        return token;
    }

    /// <summary>
    /// Replays the result of an already committed /raid-start announcement.
    /// SPT's POST transport can resend an identical body after losing the first
    /// response; creating another token or reporting failure would leave the
    /// client unable to consume or cancel the snapshot that is already Armed.
    /// Only the same live logical request receives the original token.
    /// </summary>
    public bool TryReplayArmedRequest(
        MongoId sessionId,
        string? map,
        string? mode,
        bool protectPitFireTeam,
        string? requestId,
        out string? armToken,
        string? areaId = null,
        int? areaTeamSize = null,
        string? deathmatchHostility = null,
        int? participants = null,
        string? difficulty = null)
    {
        armToken = null;
        if (!DeathmatchSelection.TryResolve(mode, deathmatchHostility, out var frozenHostility, out _)
            || !ArenaDifficultyPolicy.TryParse(difficulty, out var frozenDifficulty)
            || !ArenaAreaCatalog.TryResolve(areaId, map, mode, protectPitFireTeam, out var area, out _)
            || !ArenaAreaCatalog.TryResolveTeamSize(area, mode, protectPitFireTeam, areaTeamSize, out int selectedSize, out _)
            || !ArenaParticipantPolicy.TryResolve(map!, mode!, area != null, protectPitFireTeam,
                participants, out var selectedParticipants, out _))
            return false;
        lock (_lock)
        {
            if (!_sessions.TryGetValue(sessionId.ToString(), out var entry)
                || entry.State != ArenaSessionState.Armed
                || string.IsNullOrWhiteSpace(entry.ArmToken)
                || !string.Equals(entry.ArmToken, requestId, StringComparison.Ordinal)
                || entry.ProtectPitFireTeam != protectPitFireTeam
                || !string.Equals(entry.AreaId, ArenaAreaCatalog.NormalizeId(areaId!), StringComparison.Ordinal)
                || entry.AreaTeamSize != selectedSize
                || entry.Participants != selectedParticipants
                || entry.Difficulty != frozenDifficulty
                || !string.Equals(entry.DeathmatchHostility, frozenHostility, StringComparison.Ordinal)
                || !string.Equals(entry.Map, map, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(entry.Mode, mode, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var age = DateTime.UtcNow - entry.ArmedAtUtc;
            if (age.TotalSeconds > ArenaContext.Config.ArmedFlagTtlSeconds)
                return false;

            armToken = entry.ArmToken;
            return true;
        }
    }

    /// <summary>
    /// Reserve the exact PFT transaction boundary before the main-profile
    /// snapshot. The write lease first drains already-running PFT operations;
    /// state and file protection are then published together before new work can
    /// resume. Preparing cannot be consumed as a raid arm.
    /// </summary>
    public bool BeginTeamArmPreparation(
        MongoId sessionId,
        string map,
        string? mode,
        string armToken,
        int? areaTeamSize = null)
        => BeginArmPreparation(
            sessionId,
            map,
            mode,
            protectPitFireTeam: true,
            armToken,
            areaTeamSize: areaTeamSize);

    public bool BeginArmPreparation(
        MongoId sessionId,
        string map,
        string? mode,
        bool protectPitFireTeam,
        string armToken,
        string? areaId = null,
        int? areaTeamSize = null,
        string? deathmatchHostility = null,
        int? participants = null,
        string? difficulty = null)
    {
        if (!Protocol.IsLifecycleRequestId(armToken)
            || !DeathmatchSelection.TryResolve(mode, deathmatchHostility, out var frozenHostility, out _)
            || !ArenaDifficultyPolicy.TryParse(difficulty, out var frozenDifficulty)
            || !ArenaAreaCatalog.TryResolve(areaId!, map, mode!, protectPitFireTeam, out var area, out _)
            || !ArenaAreaCatalog.TryResolveTeamSize(area, mode, protectPitFireTeam, areaTeamSize, out int selectedSize, out _)
            || !ArenaParticipantPolicy.TryResolve(map, mode!, area != null, protectPitFireTeam,
                participants, out var selectedParticipants, out _))
            return false;

        string key = sessionId.ToString();
        if (protectPitFireTeam || _externalPersistenceInstalled())
        {
            if (!PitFireTeamOperationGate.TryReserveProfileBoundary(TimeSpan.FromSeconds(15), out var boundary))
            {
                logger.Warning(
                    "[ArenaMode] PitFireTeam pending operations did not settle within 15s; " +
                    "protected Arena arm rejected before snapshot.");
                return false;
            }
            using (boundary)
            {
                lock (_lock)
                    return PublishArmPreparationLocked(
                        key,
                        map,
                        mode,
                        protectPitFireTeam,
                        armToken,
                        ArenaAreaCatalog.NormalizeId(areaId!), selectedSize, frozenHostility, selectedParticipants, frozenDifficulty);
            }
        }

        lock (_lock)
            return PublishArmPreparationLocked(
                key,
                map,
                mode,
                protectPitFireTeam,
                armToken,
                ArenaAreaCatalog.NormalizeId(areaId!), selectedSize, frozenHostility, selectedParticipants, frozenDifficulty);
    }

    private bool PublishArmPreparationLocked(
        string key,
        string map,
        string? mode,
        bool protectPitFireTeam,
        string armToken,
        string areaId,
        int areaTeamSize,
        string? deathmatchHostility,
        int? participants,
        ArenaDifficultyStep difficulty)
    {
        if (_sessions.TryGetValue(key, out var existing)
            && existing.State != ArenaSessionState.Idle)
        {
            return false;
        }

        _sessions[key] = new SessionEntry
        {
            State = ArenaSessionState.Preparing,
            Map = map.ToLowerInvariant(),
            Mode = mode,
            DeathmatchHostility = deathmatchHostility,
            Participants = participants,
            Difficulty = difficulty,
            ParticipantBosses = FreezeParticipantBosses(map, mode, participants),
            AreaId = areaId,
            AreaTeamSize = areaTeamSize,
            ArmedAtUtc = DateTime.UtcNow,
            ProtectPitFireTeam = protectPitFireTeam,
            ProtectExternalPersistence = protectPitFireTeam || _externalPersistenceInstalled(),
            ArmToken = armToken,
            ClientRaidStarted = false,
            LocationMutationReady = false,
            LocationMutationFailure = null,
        };
        if (_sessions[key].ProtectExternalPersistence)
        {
            _pitFireTeamGuard.BeginArmed(
                key,
                PreparationProtectionTtl());
        }

        logger.Debug(
            $"[ArenaMode] Reserved {(protectPitFireTeam ? "PitFireTeam " : string.Empty)}" +
            $"profile boundary for session {key} before snapshot.");
        return true;
    }

    public bool CompleteTeamArmPreparation(MongoId sessionId)
        => CompleteArmPreparation(sessionId);

    public bool CompleteArmPreparation(MongoId sessionId)
    {
        string key = sessionId.ToString();
        lock (_lock)
        {
            if (!_sessions.TryGetValue(key, out var entry)
                || entry.State != ArenaSessionState.Preparing)
            {
                return false;
            }

            entry.State = ArenaSessionState.Armed;
            entry.ArmedAtUtc = DateTime.UtcNow;
            // Preparing has a deliberately longer safety window because the
            // snapshot duration is outside the session lock. Once capture is
            // complete, restart the normal armed TTL from this exact boundary.
            if (entry.ProtectExternalPersistence)
                _pitFireTeamGuard.BeginArmed(key, ArmedProtectionTtl());
            logger.Debug(
                $"[ArenaMode] Completed protected PitFireTeam arm for session {sessionId}: " +
                $"map={entry.Map}, mode={entry.Mode}.");
            return true;
        }
    }

    public void CancelArmPreparation(MongoId sessionId)
    {
        string key = sessionId.ToString();
        lock (_lock)
        {
            if (!_sessions.TryGetValue(key, out var entry)
                || entry.State != ArenaSessionState.Preparing)
            {
                return;
            }

            entry.State = ArenaSessionState.Idle;
            entry.AreaId = ArenaAreaCatalog.FullMapId;
            entry.DeathmatchHostility = null;
            entry.Participants = null;
            entry.Difficulty = ArenaDifficultyStep.Maximum;
            entry.ParticipantBosses = false;
            entry.KitsJson = entry.LadderJson = entry.LadderPoolJson = null;
            entry.ProtectPitFireTeam = false;
            entry.ProtectExternalPersistence = false;
            entry.ArmToken = null;
            entry.ClientRaidStarted = false;
            entry.LocationMutationReady = false;
            entry.LocationMutationFailure = null;
            entry.LocationClone = null;
            _pitFireTeamGuard.Clear(key);
        }
    }

    /// <summary>
    /// Makes the complete local-start claim under one session lock. Every
    /// request carrying Arena's marker fails closed unless it is the exact live
    /// arm. Untagged requests never recover, discard or mutate an Arena-owned
    /// snapshot implicitly; recovery is an explicit token-bound route.
    /// </summary>
    public ArenaLocalRaidStartDisposition ProcessLocalRaidStart(
        MongoId sessionId,
        string? location,
        string? nativeStartIdentity = null)
    {
        string key = sessionId.ToString();
        bool arenaTagged = Protocol.HasNativeStartMarker(nativeStartIdentity ?? string.Empty);
        lock (_lock)
        {
            if (!_sessions.TryGetValue(key, out var entry))
            {
                return arenaTagged
                    ? ArenaLocalRaidStartDisposition.RejectedArenaStart
                    : ArenaLocalRaidStartDisposition.Ordinary;
            }

            if (entry.State == ArenaSessionState.InRaid)
            {
                if (!string.IsNullOrWhiteSpace(entry.NativeStartIdentity)
                    && string.Equals(
                        entry.NativeStartIdentity,
                        nativeStartIdentity,
                        StringComparison.Ordinal))
                {
                    return ArenaLocalRaidStartDisposition.DuplicateArenaStart;
                }

                return arenaTagged
                    ? ArenaLocalRaidStartDisposition.RejectedArenaStart
                    : ArenaLocalRaidStartDisposition.ProtectedTransitionInProgress;
            }

            if (entry.State is ArenaSessionState.Preparing
                or ArenaSessionState.FinalizingEnd
                or ArenaSessionState.RecoveringStartFailure)
            {
                return ArenaLocalRaidStartDisposition.ProtectedTransitionInProgress;
            }

            if (entry.State != ArenaSessionState.Armed)
            {
                return arenaTagged
                    ? ArenaLocalRaidStartDisposition.RejectedArenaStart
                    : ArenaLocalRaidStartDisposition.Ordinary;
            }

            if (!arenaTagged)
                return ArenaLocalRaidStartDisposition.ProtectedTransitionInProgress;

            var age = DateTime.UtcNow - entry.ArmedAtUtc;
            if (age.TotalSeconds > ArenaContext.Config.ArmedFlagTtlSeconds)
            {
                logger.Warning(
                    $"[ArenaMode] Rejected expired Arena local-start after {age.TotalSeconds:0}s; " +
                    "the token-bound cancellation route still owns its snapshot.");
                return ArenaLocalRaidStartDisposition.RejectedArenaStart;
            }

            if (location == null || !string.Equals(entry.Map, location, StringComparison.OrdinalIgnoreCase))
            {
                logger.Warning(
                    $"[ArenaMode] Rejected Arena local-start for '{location}'; exact arm owns '{entry.Map}'.");
                return ArenaLocalRaidStartDisposition.RejectedArenaStart;
            }

            if (!Protocol.IsNativeStartIdentity(
                    nativeStartIdentity ?? string.Empty,
                    entry.ArmToken!))
            {
                logger.Error(
                    "[ArenaMode] Armed raid reached native local-start without its exact arm identity; start rejected.");
                return ArenaLocalRaidStartDisposition.RejectedArenaStart;
            }

            // Recheck the immutable arm at native consumption as well as at
            // preparation/replay. A formerly supported pair must not bypass the
            // current map contract through an already published arm.
            if (!ArenaAreaCatalog.TryResolve(entry.AreaId, entry.Map, entry.Mode,
                    entry.ProtectPitFireTeam, out _, out var admissionFailure))
            {
                logger.Warning($"[ArenaMode] Rejected Arena local-start: {admissionFailure}");
                return ArenaLocalRaidStartDisposition.RejectedArenaStart;
            }

            entry.State = ArenaSessionState.InRaid;
            entry.InRaidAtUtc = DateTime.UtcNow;
            // A raid STARTS here, so the round counter starts over with it. The same entry
            // returns to InRaid in AbortNativeEndFinalization (a native end that failed and
            // is retried): that is the SAME raid resuming, whose reports must survive, so
            // the reset lives only at this transition and not at the resume.
            entry.TacticalRound = 1;
            entry.TacticalReportSeq = 0;
            entry.ClientRaidStarted = false;
            entry.NativeStartIdentity = nativeStartIdentity;
            entry.NativeStartTaskSettled = false;
            entry.NativeEndIdentity = null;
            entry.LastCompletedArmToken = null;
            entry.NativeEndCompletedAtUtc = default;
            if (entry.ProtectExternalPersistence)
            {
                _pitFireTeamGuard.BeginRaid(
                    key,
                    TimeSpan.FromMinutes(Math.Max(1, ArenaContext.Config.RaidTimeMinutes) + 15));
            }
            Patches.ArenaBotTierScalePatch.ResetReporting();

            // KitCatalog preloads while Armed, before this native request. Keep
            // that exact result, or draw here if no catalogue was requested yet.
            EnsureWeaponCatalogsLocked(entry);
            return ArenaLocalRaidStartDisposition.ArenaStarted;
        }
    }

    /// <summary>
    /// Binds the exact server id produced by SPT's successful native start to
    /// this arm before the response is serialized. The client receives and later
    /// returns this full value; an invented map/side prefix is never accepted.
    /// </summary>
    public bool BindNativeEndIdentity(
        MongoId sessionId,
        string nativeStartIdentity,
        string nativeServerId,
        out string? boundNativeEndIdentity)
    {
        boundNativeEndIdentity = null;
        if (string.IsNullOrWhiteSpace(nativeServerId)
            || Protocol.HasNativeEndMarker(nativeServerId))
        {
            return false;
        }

        lock (_lock)
        {
            if (!_sessions.TryGetValue(sessionId.ToString(), out var entry)
                || entry.State != ArenaSessionState.InRaid
                || string.IsNullOrWhiteSpace(entry.ArmToken)
                || !string.Equals(
                    entry.NativeStartIdentity,
                    nativeStartIdentity,
                    StringComparison.Ordinal))
            {
                return false;
            }

            string exact = Protocol.BuildNativeEndIdentity(
                nativeServerId,
                entry.ArmToken);
            if (!string.IsNullOrWhiteSpace(entry.NativeEndIdentity)
                && !string.Equals(entry.NativeEndIdentity, exact, StringComparison.Ordinal))
            {
                return false;
            }

            entry.NativeEndIdentity = exact;
            entry.NativeStartTaskSettled = true;
            boundNativeEndIdentity = exact;
            return true;
        }
    }

    public void MarkNativeStartTaskSettled(
        MongoId sessionId,
        string nativeStartIdentity)
    {
        lock (_lock)
        {
            if (_sessions.TryGetValue(sessionId.ToString(), out var entry)
                && entry.State == ArenaSessionState.InRaid
                && string.Equals(
                    entry.NativeStartIdentity,
                    nativeStartIdentity,
                    StringComparison.Ordinal))
            {
                entry.NativeStartTaskSettled = true;
            }
        }
    }

    public bool CanReplayNativeStartResponse(
        MongoId sessionId,
        string nativeStartIdentity)
    {
        lock (_lock)
        {
            return _sessions.TryGetValue(sessionId.ToString(), out var entry)
                   && entry.State == ArenaSessionState.InRaid
                   && entry.NativeStartTaskSettled
                   && !string.IsNullOrWhiteSpace(entry.NativeEndIdentity)
                   && string.Equals(
                       entry.NativeStartIdentity,
                       nativeStartIdentity,
                       StringComparison.Ordinal);
        }
    }

    public bool OwnsNativeStartTransaction(
        MongoId sessionId,
        string nativeStartIdentity)
    {
        lock (_lock)
        {
            return _sessions.TryGetValue(sessionId.ToString(), out var entry)
                   && entry.State == ArenaSessionState.InRaid
                   && string.Equals(
                       entry.NativeStartIdentity,
                       nativeStartIdentity,
                       StringComparison.Ordinal);
        }
    }

    public bool ConfirmClientRaidStarted(
        MongoId sessionId,
        string? armToken,
        string? nativeEndIdentity)
    {
        lock (_lock)
        {
            if (!_sessions.TryGetValue(sessionId.ToString(), out var entry)
                || entry.State != ArenaSessionState.InRaid
                || !entry.NativeStartTaskSettled
                || string.IsNullOrWhiteSpace(entry.NativeEndIdentity)
                || !string.Equals(
                    entry.NativeEndIdentity,
                    nativeEndIdentity,
                    StringComparison.Ordinal)
                || !ArmTokenMatches(entry, armToken))
            {
                return false;
            }

            if (RequiresValidatedLocation(entry)
                && !IsAreaLocationReady(entry, out _))
                return false;

            entry.ClientRaidStarted = true;
            return true;
        }
    }

    public bool IsClientRaidStarted(MongoId sessionId)
    {
        lock (_lock)
        {
            return _sessions.TryGetValue(sessionId.ToString(), out var entry)
                   && entry.State == ArenaSessionState.InRaid
                   && entry.ClientRaidStarted;
        }
    }

    public bool TryBeginFailedStartRecovery(MongoId sessionId, string? armToken)
    {
        lock (_lock)
        {
            if (!_sessions.TryGetValue(sessionId.ToString(), out var entry)
                || entry.State != ArenaSessionState.InRaid
                || entry.ClientRaidStarted
                || !entry.NativeStartTaskSettled
                || !ArmTokenMatches(entry, armToken))
            {
                return false;
            }

            entry.State = ArenaSessionState.RecoveringStartFailure;
            return true;
        }
    }

    public bool CanRetryFailedStartRecovery(MongoId sessionId, string? armToken)
    {
        lock (_lock)
        {
            return _sessions.TryGetValue(sessionId.ToString(), out var entry)
                   && entry.State == ArenaSessionState.RecoveringStartFailure
                   && !entry.ClientRaidStarted
                   && ArmTokenMatches(entry, armToken);
        }
    }

    public bool TryBeginArmedCancellation(MongoId sessionId, string? armToken)
    {
        lock (_lock)
        {
            if (!_sessions.TryGetValue(sessionId.ToString(), out var entry)
                || entry.State != ArenaSessionState.Armed
                || !ArmTokenMatches(entry, armToken))
            {
                return false;
            }

            // Keep the guard until the router has discarded the matching
            // snapshot, then MarkIdle clears both atomically visible pieces.
            entry.State = ArenaSessionState.RecoveringStartFailure;
            return true;
        }
    }

    public string? GetArmToken(MongoId sessionId)
    {
        lock (_lock)
        {
            return _sessions.TryGetValue(sessionId.ToString(), out var entry)
                ? entry.ArmToken
                : null;
        }
    }

    /// <summary>One atomic, confirmed native transaction for reward capture admission.</summary>
    internal bool TryGetRewardSession(MongoId sessionId, out string armToken,
        out string nativeEndIdentity, out string mode, out bool team, out bool ffa)
    {
        lock (_lock)
        {
            armToken = nativeEndIdentity = mode = string.Empty;
            team = ffa = false;
            if (!_sessions.TryGetValue(sessionId.ToString(), out var entry)
                || entry.State != ArenaSessionState.InRaid || !entry.NativeStartTaskSettled
                || !entry.ClientRaidStarted || string.IsNullOrEmpty(entry.ArmToken)
                || string.IsNullOrEmpty(entry.NativeEndIdentity) || string.IsNullOrEmpty(entry.Mode))
                return false;
            armToken = entry.ArmToken;
            nativeEndIdentity = entry.NativeEndIdentity;
            mode = entry.Mode;
            team = entry.ProtectPitFireTeam;
            ffa = entry.DeathmatchHostility == DeathmatchSelection.FreeForAll;
            return true;
        }
    }

    public bool IsInRaid(MongoId sessionId)
    {
        lock (_lock)
        {
            return _sessions.TryGetValue(sessionId.ToString(), out var entry)
                   && entry.State == ArenaSessionState.InRaid;
        }
    }

    /// <summary>The immutable area belongs to one non-idle arm, never a later ordinary raid.</summary>
    public string GetAreaId(MongoId sessionId)
    {
        lock (_lock)
        {
            return _sessions.TryGetValue(sessionId.ToString(), out var entry)
                   && entry.State != ArenaSessionState.Idle
                   && !string.IsNullOrEmpty(entry.ArmToken)
                ? entry.AreaId : ArenaAreaCatalog.FullMapId;
        }
    }

    /// <summary>Zero is the legacy protocol; a new-area size stays frozen until the arm is idle.</summary>
    public int GetAreaTeamSize(MongoId sessionId)
    {
        lock (_lock)
        {
            return _sessions.TryGetValue(sessionId.ToString(), out var entry)
                   && entry.State != ArenaSessionState.Idle
                   && !string.IsNullOrEmpty(entry.ArmToken)
                ? entry.AreaTeamSize : 0;
        }
    }

    /// <summary>One reserved local slot is included, even while that player is dead.</summary>
    public int? GetParticipants(MongoId sessionId)
    {
        lock (_lock)
            return _sessions.TryGetValue(sessionId.ToString(), out var entry)
                   && entry.State != ArenaSessionState.Idle && !string.IsNullOrEmpty(entry.ArmToken)
                ? entry.Participants : null;
    }

    /// <summary>The frozen step of the current non-idle arm; Maximum when there is none.</summary>
    public ArenaDifficultyStep GetDifficulty(MongoId sessionId)
    {
        lock (_lock)
            return _sessions.TryGetValue(sessionId.ToString(), out var entry)
                   && entry.State != ArenaSessionState.Idle && !string.IsNullOrEmpty(entry.ArmToken)
                ? entry.Difficulty : ArenaDifficultyStep.Maximum;
    }

    /// <summary>Frozen at preparation, never recomputed by a retry or config reload.</summary>
    public bool GetParticipantBosses(MongoId sessionId)
    {
        lock (_lock)
            return _sessions.TryGetValue(sessionId.ToString(), out var entry)
                   && entry.State != ArenaSessionState.Idle && !string.IsNullOrEmpty(entry.ArmToken)
                   && entry.ParticipantBosses;
    }

    private static bool FreezeParticipantBosses(string map, string? mode, int? participants)
        => participants.HasValue && ArenaParticipantPolicy.IsSolo(mode!)
           && string.Equals(map, ArenaMapCatalog.LabyrinthId, StringComparison.OrdinalIgnoreCase)
           && ArenaContext.Config.Maps.TryGetValue(map.ToLowerInvariant(), out var mapConfig)
           && mapConfig.Enabled && !mapConfig.DisableBosses;

    /// <summary>Only the current non-idle arm may expose its negotiated relation.</summary>
    public string? GetDeathmatchHostility(MongoId sessionId)
    {
        lock (_lock)
        {
            return _sessions.TryGetValue(sessionId.ToString(), out var entry)
                   && entry.State != ArenaSessionState.Idle
                   && !string.IsNullOrEmpty(entry.ArmToken)
                ? entry.DeathmatchHostility : null;
        }
    }

    /// <summary>
    /// A bounded or participant-managed raid may leave native server start only
    /// after its exact clone was filtered. Legacy full maps retain their behavior.
    /// </summary>
    public bool ValidateAreaLocation(MongoId sessionId, out string? reason)
    {
        lock (_lock)
        {
            if (!_sessions.TryGetValue(sessionId.ToString(), out var entry)
                || entry.State != ArenaSessionState.InRaid)
            {
                reason = "the exact Arena raid is no longer active";
                return false;
            }
            return IsAreaLocationReady(entry, out reason);
        }
    }

    public bool ValidateAreaResponse(MongoId sessionId, object? responseLocation, out string? reason)
    {
        lock (_lock)
        {
            if (!_sessions.TryGetValue(sessionId.ToString(), out var entry)
                || entry.State != ArenaSessionState.InRaid)
            {
                reason = "the exact Arena raid is no longer active";
                return false;
            }
            if (RequiresValidatedLocation(entry)
                && !ReferenceEquals(entry.LocationClone, responseLocation))
            {
                reason = "the protected Arena response did not retain its exact filtered location clone";
                return false;
            }
            return IsAreaLocationReady(entry, out reason);
        }
    }

    private static bool RequiresValidatedLocation(SessionEntry entry)
        => entry.AreaId != ArenaAreaCatalog.FullMapId || entry.Participants.HasValue;

    private static bool IsAreaLocationReady(SessionEntry entry, out string? reason)
    {
        reason = null;
        if (!RequiresValidatedLocation(entry))
            return true;
        if (!ArenaAreaCatalog.TryResolve(entry.AreaId, entry.Map!, entry.Mode!,
                entry.ProtectPitFireTeam, out _, out reason))
            return false;
        if (entry.LocationMutationReady
            && entry.LocationClone is SPTarkov.Server.Core.Models.Eft.Common.LocationBase location
            && string.IsNullOrEmpty(entry.LocationMutationFailure))
        {
            try
            {
                if (entry.Participants.HasValue)
                    ArenaLocationMutator.ValidateParticipantPopulation(location, entry.Map!, entry.Mode!, entry.Participants.Value);
                ArenaLocationMutator.ValidateAreaSpawns(location, entry.Mode, entry.AreaId, entry.AreaTeamSize);
                return true;
            }
            catch (Exception ex)
            {
                reason = ex.GetBaseException().Message;
                return false;
            }
        }
        reason = entry.LocationMutationFailure ?? "the required Arena location filter has not completed";
        return false;
    }

    public bool IsProtectedTeamRaid(MongoId sessionId)
    {
        lock (_lock)
        {
            return _sessions.TryGetValue(sessionId.ToString(), out var entry)
                   && entry.State == ArenaSessionState.InRaid
                   && entry.ProtectPitFireTeam;
        }
    }

    /// <summary>
    /// Atomically classify the retryable native local-end request. The exact
    /// arm token appended by the client is both the claim identity and the
    /// completed-request tombstone; a delayed end from another raid is never
    /// allowed to touch a protected snapshot.
    /// </summary>
    public ArenaLocalRaidEndDisposition ClassifyLocalRaidEnd(
        MongoId sessionId,
        string? nativeEndIdentity)
    {
        string key = sessionId.ToString();
        bool arenaTagged = Protocol.HasNativeEndMarker(nativeEndIdentity ?? string.Empty);
        lock (_lock)
        {
            if (IsCompletedNativeEndLocked(key, nativeEndIdentity))
                return ArenaLocalRaidEndDisposition.CompletedArenaEndRetry;

            if (!_sessions.TryGetValue(key, out var entry))
            {
                return arenaTagged
                    ? ArenaLocalRaidEndDisposition.RejectedProtectedEnd
                    : ArenaLocalRaidEndDisposition.Ordinary;
            }

            bool exactRecordedEnd = !string.IsNullOrWhiteSpace(nativeEndIdentity)
                && string.Equals(
                    entry.NativeEndIdentity,
                    nativeEndIdentity,
                    StringComparison.Ordinal);

            if (entry.State == ArenaSessionState.FinalizingEnd)
            {
                return exactRecordedEnd
                    ? ArenaLocalRaidEndDisposition.FinalizingArenaEndRetry
                    : ArenaLocalRaidEndDisposition.RejectedProtectedEnd;
            }

            if (entry.State == ArenaSessionState.Idle)
            {
                return arenaTagged
                    ? ArenaLocalRaidEndDisposition.RejectedProtectedEnd
                    : ArenaLocalRaidEndDisposition.Ordinary;
            }

            if (entry.State != ArenaSessionState.InRaid)
                return ArenaLocalRaidEndDisposition.RejectedProtectedEnd;

            return MatchesNativeEndIdentity(entry, nativeEndIdentity)
                ? ArenaLocalRaidEndDisposition.FirstArenaEnd
                : ArenaLocalRaidEndDisposition.RejectedProtectedEnd;
        }
    }

    public bool BeginNativeEndFinalization(
        MongoId sessionId,
        string? nativeEndIdentity)
    {
        string key = sessionId.ToString();
        lock (_lock)
        {
            if (!_sessions.TryGetValue(key, out var entry)
                || entry.State != ArenaSessionState.InRaid
                || !MatchesNativeEndIdentity(entry, nativeEndIdentity))
            {
                return false;
            }

            entry.State = ArenaSessionState.FinalizingEnd;
            entry.NativeEndIdentity = nativeEndIdentity;
            entry.NativeEndCompletedAtUtc = default;
            if (entry.ProtectExternalPersistence)
                _pitFireTeamGuard.BeginRaid(key, ActiveBoundaryRefreshTtl());
            return true;
        }
    }

    /// <summary>
    /// Undo a first-end claim whose snapshot restore failed. The arm stays
    /// InRaid with its bound identity so the same native retry is FirstArenaEnd
    /// again, not a Finalizing retry that would persist the unrestored profile.
    /// </summary>
    public bool AbortNativeEndFinalization(
        MongoId sessionId,
        string? nativeEndIdentity)
    {
        string key = sessionId.ToString();
        lock (_lock)
        {
            if (!_sessions.TryGetValue(key, out var entry)
                || entry.State != ArenaSessionState.FinalizingEnd
                || !MatchesNativeEndIdentity(entry, nativeEndIdentity))
            {
                return false;
            }

            entry.State = ArenaSessionState.InRaid;
            entry.NativeEndCompletedAtUtc = default;
            return true;
        }
    }

    public bool CompleteNativeEndFinalization(
        MongoId sessionId,
        string? nativeEndIdentity,
        Action? beforeRelease = null)
    {
        string key = sessionId.ToString();
        lock (_lock)
        {
            if (!_sessions.TryGetValue(key, out var entry)
                || entry.State != ArenaSessionState.FinalizingEnd
                || string.IsNullOrWhiteSpace(nativeEndIdentity)
                || !string.Equals(
                    entry.NativeEndIdentity,
                    nativeEndIdentity,
                    StringComparison.Ordinal))
            {
                return false;
            }

            bool protectPitFireTeam = entry.ProtectExternalPersistence;
            string? completedArmToken = entry.ArmToken;
            // The restored disk image belongs to this transaction until this
            // lock releases it. A new arm cannot replace reward capture state
            // between durable proof and receipt publication.
            try { beforeRelease?.Invoke(); }
            catch (Exception e)
            {
                logger.Warning($"[ArenaMode] Reward finalization unavailable ({e.GetType().Name}); profile protection completed.");
            }
            entry.State = ArenaSessionState.Idle;
            entry.AreaId = ArenaAreaCatalog.FullMapId;
            entry.DeathmatchHostility = null;
            entry.Participants = null;
            entry.Difficulty = ArenaDifficultyStep.Maximum;
            entry.ParticipantBosses = false;
            entry.KitsJson = entry.LadderJson = entry.LadderPoolJson = null;
            entry.ProtectPitFireTeam = false;
            entry.ProtectExternalPersistence = false;
            entry.ArmToken = null;
            entry.ClientRaidStarted = false;
            entry.NativeStartIdentity = null;
            entry.NativeStartTaskSettled = false;
            entry.LastCompletedArmToken = completedArmToken;
            entry.NativeEndCompletedAtUtc = DateTime.UtcNow;
            entry.LocationMutationReady = false;
            entry.LocationMutationFailure = null;
            entry.LocationClone = null;

            if (protectPitFireTeam)
                _pitFireTeamGuard.BeginPostRaidFinalization(key);
            else
                _pitFireTeamGuard.Clear(key);

            RememberCompletedNativeEndLocked(key, nativeEndIdentity);
            return true;
        }
    }

    public bool TryGetFinalizingNativeEnd(
        MongoId sessionId,
        string? armToken,
        out string? nativeEndIdentity)
    {
        lock (_lock)
        {
            if (_sessions.TryGetValue(sessionId.ToString(), out var entry)
                && entry.State == ArenaSessionState.FinalizingEnd
                && ArmTokenMatches(entry, armToken)
                && !string.IsNullOrWhiteSpace(entry.NativeEndIdentity))
            {
                nativeEndIdentity = entry.NativeEndIdentity;
                return true;
            }
        }

        nativeEndIdentity = null;
        return false;
    }

    public bool TryGetCrashRecoveryNativeEnd(
        MongoId sessionId,
        string? armToken,
        out string? nativeEndIdentity)
    {
        lock (_lock)
        {
            if (_sessions.TryGetValue(sessionId.ToString(), out var entry)
                && entry.State == ArenaSessionState.InRaid
                && entry.ClientRaidStarted
                && entry.NativeStartTaskSettled
                && ArmTokenMatches(entry, armToken)
                && !string.IsNullOrWhiteSpace(entry.NativeEndIdentity))
            {
                nativeEndIdentity = entry.NativeEndIdentity;
                return true;
            }
        }

        nativeEndIdentity = null;
        return false;
    }

    public bool IsCompletedNativeEndArm(MongoId sessionId, string? armToken)
    {
        if (string.IsNullOrWhiteSpace(armToken))
            return false;

        lock (_lock)
        {
            return _sessions.TryGetValue(sessionId.ToString(), out var entry)
                   && entry.State == ArenaSessionState.Idle
                   && string.Equals(
                       entry.LastCompletedArmToken,
                       armToken,
                       StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Records the server prerequisite for a protected 5v5. The client checks
    /// this after /client/match/local/start and aborts before play if the clone
    /// could not be made silent. Otherwise Arena's five requested opponents
    /// would be mixed with the map's vanilla waves.
    /// </summary>
    public void MarkLocationMutationReady(MongoId sessionId)
    {
        lock (_lock)
        {
            if (_sessions.TryGetValue(sessionId.ToString(), out var entry)
                && entry.State == ArenaSessionState.InRaid)
            {
                entry.LocationMutationReady = true;
                entry.LocationMutationFailure = null;
            }
        }
    }

    public void MarkLocationMutationFailed(MongoId sessionId, string reason)
    {
        lock (_lock)
        {
            if (_sessions.TryGetValue(sessionId.ToString(), out var entry)
                && entry.State == ArenaSessionState.InRaid)
            {
                entry.LocationMutationReady = false;
                entry.LocationMutationFailure = string.IsNullOrWhiteSpace(reason)
                    ? "location mutation failed"
                    : reason;
            }
        }
    }

    public (bool protectedTeam, bool locationReady, string? failure)
        GetProtectedTeamRaidValidation(MongoId sessionId)
    {
        lock (_lock)
        {
            if (!_sessions.TryGetValue(sessionId.ToString(), out var entry)
                || entry.State != ArenaSessionState.InRaid
                || !entry.ProtectPitFireTeam)
            {
                return (false, false, "the server has no protected PitFireTeam raid for this session");
            }

            return (
                true,
                entry.LocationMutationReady,
                entry.LocationMutationFailure ?? (entry.LocationMutationReady
                    ? null
                    : "the Arena location mutation has not completed"));
        }
    }

    public bool IsArmedOrInRaid(MongoId sessionId)
    {
        lock (_lock)
        {
            return _sessions.TryGetValue(sessionId.ToString(), out var entry)
                   && entry.State != ArenaSessionState.Idle;
        }
    }

    public void MarkIdle(MongoId sessionId)
    {
        string key = sessionId.ToString();
        lock (_lock)
        {
            if (_sessions.TryGetValue(key, out var entry))
            {
                entry.State = ArenaSessionState.Idle;
                entry.AreaId = ArenaAreaCatalog.FullMapId;
                entry.DeathmatchHostility = null;
                entry.Participants = null;
                entry.Difficulty = ArenaDifficultyStep.Maximum;
                entry.ParticipantBosses = false;
                entry.KitsJson = entry.LadderJson = entry.LadderPoolJson = null;
                entry.ProtectPitFireTeam = false;
                entry.ProtectExternalPersistence = false;
                entry.ArmToken = null;
                entry.ClientRaidStarted = false;
                entry.NativeStartIdentity = null;
                entry.NativeStartTaskSettled = false;
                entry.NativeEndIdentity = null;
                entry.LastCompletedArmToken = null;
                entry.NativeEndCompletedAtUtc = default;
                entry.LocationMutationReady = false;
                entry.LocationMutationFailure = null;
                entry.LocationClone = null;
            }

            _pitFireTeamGuard.Clear(key);
        }
    }

    /// <summary>
    /// The main profile is restored synchronously during local/end, but
    /// PitFireTeam can queue follower results from client teardown. Keep its
    /// separate store protected for a short, bounded period after Arena becomes
    /// idle so those late tasks cannot escape the snapshot boundary.
    /// </summary>
    public bool BeginPostRaidFinalization(MongoId sessionId)
    {
        string key = sessionId.ToString();
        bool protectPitFireTeam = false;
        lock (_lock)
        {
            if (_sessions.TryGetValue(key, out var entry))
            {
                protectPitFireTeam = entry.ProtectExternalPersistence;
                entry.State = ArenaSessionState.Idle;
                entry.AreaId = ArenaAreaCatalog.FullMapId;
                entry.DeathmatchHostility = null;
                entry.Participants = null;
                entry.Difficulty = ArenaDifficultyStep.Maximum;
                entry.ParticipantBosses = false;
                entry.KitsJson = entry.LadderJson = entry.LadderPoolJson = null;
                entry.ArmToken = null;
                entry.ClientRaidStarted = false;
                entry.NativeStartIdentity = null;
                entry.NativeStartTaskSettled = false;
                entry.NativeEndIdentity = null;
                entry.LastCompletedArmToken = null;
                entry.NativeEndCompletedAtUtc = default;
                entry.LocationMutationReady = false;
                entry.LocationMutationFailure = null;
                entry.LocationClone = null;
            }

            if (protectPitFireTeam)
                _pitFireTeamGuard.BeginPostRaidFinalization(key);
            else
                _pitFireTeamGuard.Clear(key);
        }

        return protectPitFireTeam;
    }

    public bool IsExternalProfileWriteProtected(MongoId sessionId)
    {
        string key = sessionId.ToString();
        lock (_lock)
        {
            if (_sessions.TryGetValue(key, out var entry)
                && entry.ProtectExternalPersistence
                && entry.State != ArenaSessionState.Idle)
            {
                // The timer is only a leak limiter for an abandoned guard object;
                // it must never reopen a still-owned main-profile snapshot. Any
                // access refreshes the bounded low-level window while the session
                // state proves that recovery has not closed the boundary.
                _pitFireTeamGuard.BeginRaid(key, ActiveBoundaryRefreshTtl());
                return true;
            }

            return _pitFireTeamGuard.IsProtected(key);
        }
    }

    /// <summary>
    /// The time the PitFireTeam post-raid finalization window still has for this session, or null.
    /// Only an Idle session with a window opened by <see cref="BeginPostRaidFinalization"/> or by the
    /// native end's completion reports one: an armed or running session refreshes its guard window on
    /// every access (see <see cref="IsExternalProfileWriteProtected"/>), and that countdown is an
    /// artefact of the leak limiter, never something a client may wait out. Read-only; the raid-start
    /// refusal that uses <see cref="IsExternalProfileWriteProtected"/> is unchanged and stays the fallback.
    /// </summary>
    public TimeSpan? GetPostRaidSettleRemaining(MongoId sessionId)
    {
        string key = sessionId.ToString();
        lock (_lock)
        {
            if (!_sessions.TryGetValue(key, out var entry) || entry.State != ArenaSessionState.Idle)
                return null;

            return _pitFireTeamGuard.PostRaidFinalizationRemaining(key);
        }
    }

    public bool AnyExternalProfileWriteProtection()
    {
        lock (_lock)
        {
            RefreshOpenProtectedBoundariesLocked();
            return _pitFireTeamGuard.AnyProtected();
        }
    }

    public bool IsSoleExternalProfileProtection(MongoId sessionId)
    {
        lock (_lock)
        {
            RefreshOpenProtectedBoundariesLocked();
            return _pitFireTeamGuard.IsSoleProtectedSession(sessionId.ToString());
        }
    }

    public bool IsGlobalExternalMutationAuthorized()
    {
        lock (_lock)
        {
            RefreshOpenProtectedBoundariesLocked();
            return _pitFireTeamGuard.IsEveryProtectedSessionAuthorized(
                PitFireTeamManagementScope.Authorizes);
        }
    }

    public bool ShouldBlockPitFireTeamFileMutation(
        string? filePath,
        string? pitFireTeamModPath,
        out string? protectedSessionId)
    {
        lock (_lock)
        {
            RefreshOpenProtectedBoundariesLocked();
            return _pitFireTeamGuard.ShouldBlockFileMutation(
                filePath,
                pitFireTeamModPath,
                out protectedSessionId);
        }
    }

    /// <summary>
    /// Called as soon as an ordinary raid is identified. This is deliberately
    /// separate from MarkIdle: the session may already be Idle while a bounded
    /// post-raid window is still suppressing delayed PitFireTeam work.
    /// </summary>
    public void ClearExternalProfileProtection(MongoId sessionId)
    {
        lock (_lock)
            _pitFireTeamGuard.Clear(sessionId.ToString());
    }

    /// <summary>
    /// Atomically changes the PFT persistence policy from the previous Arena
    /// finalization window to an ordinary raid. The caller must hold
    /// ArenaRaidStartGate so the Arena state/snapshot checks remain stable.
    /// Existing PFT calls finish while protection is still visible; calls that
    /// enter after the write lease see the ordinary, unprotected boundary.
    /// </summary>
    internal void CutOverToOrdinaryRaid(
        MongoId sessionId,
        Func<bool> hasSnapshot)
    {
        ArgumentNullException.ThrowIfNull(hasSnapshot);
        using (PitFireTeamOperationGate.ReserveProfileBoundary())
        {
            if (IsArmedOrInRaid(sessionId) || hasSnapshot())
            {
                throw new InvalidOperationException(
                    "An Arena snapshot requires explicit token-bound recovery before ordinary local-start");
            }

            ClearExternalProfileProtection(sessionId);
        }
    }

    private static bool ArmTokenMatches(SessionEntry entry, string? armToken)
        => !string.IsNullOrWhiteSpace(armToken)
           && string.Equals(entry.ArmToken, armToken, StringComparison.Ordinal);

    private static bool MatchesNativeEndIdentity(
        SessionEntry entry,
        string? nativeEndIdentity)
    {
        return !string.IsNullOrWhiteSpace(entry.NativeEndIdentity)
               && !string.IsNullOrWhiteSpace(nativeEndIdentity)
               && string.Equals(
                   entry.NativeEndIdentity,
                   nativeEndIdentity,
                   StringComparison.Ordinal);
    }

    private bool IsCompletedNativeEndLocked(
        string sessionKey,
        string? nativeEndIdentity)
    {
        if (string.IsNullOrWhiteSpace(nativeEndIdentity)
            || !_completedNativeEnds.TryGetValue(sessionKey, out var tombstones))
        {
            return false;
        }

        PruneCompletedNativeEndsLocked(tombstones);
        return tombstones.ContainsKey(nativeEndIdentity);
    }

    private void RememberCompletedNativeEndLocked(
        string sessionKey,
        string nativeEndIdentity)
    {
        if (!_completedNativeEnds.TryGetValue(sessionKey, out var tombstones))
        {
            tombstones = new Dictionary<string, DateTime>(StringComparer.Ordinal);
            _completedNativeEnds[sessionKey] = tombstones;
        }

        PruneCompletedNativeEndsLocked(tombstones);
        tombstones[nativeEndIdentity] = DateTime.UtcNow;

        // A client cannot legitimately have many concurrent local raids. Keep a
        // small bounded history anyway so a very delayed retry from the previous
        // match stays harmless after a new Arena arm replaces SessionEntry.
        foreach (string oldest in tombstones
                     .OrderBy(pair => pair.Value)
                     .Take(Math.Max(0, tombstones.Count - 8))
                     .Select(pair => pair.Key)
                     .ToArray())
        {
            tombstones.Remove(oldest);
        }
    }

    private static void PruneCompletedNativeEndsLocked(
        Dictionary<string, DateTime> tombstones)
    {
        DateTime cutoff = DateTime.UtcNow - TimeSpan.FromHours(2);
        foreach (string expired in tombstones
                     .Where(pair => pair.Value < cutoff)
                     .Select(pair => pair.Key)
                     .ToArray())
        {
            tombstones.Remove(expired);
        }
    }

    private static TimeSpan ArmedProtectionTtl()
        => TimeSpan.FromSeconds(Math.Max(1, ArenaContext.Config.ArmedFlagTtlSeconds));

    private static TimeSpan PreparationProtectionTtl()
    {
        // Profile cloning is synchronous and normally takes milliseconds. Keep
        // a separately bounded 15-minute window so even an abnormally slow disk
        // cannot let raw PFT file work cross the snapshot; completion refreshes
        // the shorter user-configured armed TTL.
        TimeSpan armed = ArmedProtectionTtl();
        return armed > TimeSpan.FromMinutes(15)
            ? armed
            : TimeSpan.FromMinutes(15);
    }

    private static TimeSpan ActiveBoundaryRefreshTtl()
        => TimeSpan.FromMinutes(5);

    private void RefreshOpenProtectedBoundariesLocked()
    {
        foreach (var pair in _sessions)
        {
            if (pair.Value.ProtectExternalPersistence
                && pair.Value.State != ArenaSessionState.Idle)
            {
                _pitFireTeamGuard.BeginRaid(pair.Key, ActiveBoundaryRefreshTtl());
            }
        }
    }

    /// <summary>Remember the per-raid LocationBase clone so the hostility postfix can
    /// verify by reference that it is adjusting OUR arena clone, not a normal raid's.</summary>
    public void StashLocationClone(MongoId sessionId, object clone)
    {
        lock (_lock)
        {
            if (_sessions.TryGetValue(sessionId.ToString(), out var entry))
                entry.LocationClone = clone;
        }
    }

    /// <summary>
    /// Whether an InRaid entry can still plausibly BE a raid.
    ///
    /// Nothing removes session entries and only the armed flag has a deadline,
    /// so a raid that ended by crash or Alt-F4 leaves its entry claiming to be
    /// in progress for the life of the server. The map-wide lookups below would
    /// then answer for a raid that finished hours ago — and since the tier ramp
    /// clamps at its maximum, a later NORMAL raid on the same map would face
    /// fully kitted bots. The same shape of deadline the armed flag already has,
    /// with slack for a raid that ran into overtime.
    /// </summary>
    private static bool IsLiveRaid(SessionEntry entry)
    {
        if (entry.State != ArenaSessionState.InRaid)
            return false;

        if (entry.InRaidAtUtc == default)
            return false;

        var limit = TimeSpan.FromMinutes(Math.Max(1, ArenaContext.Config.RaidTimeMinutes) + 15);
        return DateTime.UtcNow - entry.InRaidAtUtc <= limit;
    }

    // An arm string can be supplied again by a caller. Retain the actual entry
    // as well, so deferred bot generation cannot attach to a replacement raid.
    internal sealed record BotTierIdentity(
        object Entry, string Session, string Map, string Arm, DateTime StartedAt);

    /// <summary>
    /// Atomically bind bot-tier generation to one exact live Arena session and
    /// its map. The protected-team flag decides whether the caller preserves
    /// SPT's native PMC-relative values or applies Arena's gear band; the mode
    /// and the frozen difficulty step choose that band (a fixed one, or the Gun
    /// Game ramp on <paramref name="elapsed"/>, the server's own wall clock).
    ///
    /// The first bot request of a raid cannot precede this context: the client
    /// sends its raid-start bot preload only after /client/match/local/start was
    /// answered (TarkovApplication.cs:2991, then LocalGame.vmethod_1 at
    /// LocalGame.cs:170), and ArenaStartLocalRaidPatch moves the session to
    /// InRaid in that request's prefix (ProcessLocalRaidStart), so no request
    /// of the armed raid needs a band outside this exact-session binding.
    /// Requests from another session on the same map must not inherit either.
    /// </summary>
    internal bool TryGetBotTierContext(
        MongoId sessionId,
        string? location,
        out TimeSpan elapsed,
        out bool protectedTeam,
        out BotTierIdentity? identity,
        out string? mode,
        out ArenaDifficultyStep step)
    {
        elapsed = TimeSpan.Zero;
        protectedTeam = false;
        identity = null;
        mode = null;
        step = ArenaDifficultyStep.Maximum;
        if (string.IsNullOrEmpty(location))
            return false;

        lock (_lock)
        {
            if (!_sessions.TryGetValue(sessionId.ToString(), out var entry)
                || !IsLiveRaid(entry)
                || !string.Equals(entry.Map, location, StringComparison.OrdinalIgnoreCase))
                return false;

            elapsed = DateTime.UtcNow - entry.InRaidAtUtc;
            protectedTeam = entry.ProtectPitFireTeam;
            mode = entry.Mode;
            step = entry.Difficulty;
            if (!string.IsNullOrEmpty(entry.ArmToken))
                identity = new(entry, sessionId.ToString(), entry.Map!, entry.ArmToken, entry.InRaidAtUtc);
            return true;
        }
    }

    /// <summary>
    /// The Tactical round the client last reported for exactly this live raid; 1 until a report
    /// arrived, and 1 for a null or stale identity and for a protected raid. A sibling of
    /// <see cref="TryGetBotTierContext"/> on purpose: that method keeps its seven parameters (its one
    /// production caller, two tests and a third-party add-on's reflection all depend on them) and gets
    /// no overload. The entry is matched by reference, so a replacement raid with the same
    /// arm string never inherits the round; a report that lands between the context read and this
    /// call only moves the answer to the newer report, which is what the band should follow.
    /// </summary>
    internal int GetTacticalRound(BotTierIdentity? identity)
    {
        if (identity == null)
            return 1;
        lock (_lock)
        {
            return _sessions.TryGetValue(identity.Session, out var entry)
                && ReferenceEquals(entry, identity.Entry)
                && IsLiveRaid(entry)
                && !entry.ProtectPitFireTeam
                ? entry.TacticalRound
                : 1;
        }
    }

    /// <summary>The stored Tactical report state of a live raid for /status; (1, 0) when there is none.</summary>
    internal (int round, int seq) GetTacticalReportState(MongoId sessionId)
    {
        lock (_lock)
        {
            return _sessions.TryGetValue(sessionId.ToString(), out var entry) && IsLiveRaid(entry)
                ? (entry.TacticalRound, entry.TacticalReportSeq)
                : (1, 0);
        }
    }

    internal enum TacticalRoundReportResult { Accepted, Duplicate, Refused }

    /// <summary>Highest round number a client may report; the real raid never gets near it.</summary>
    internal const int MaxTacticalRound = 999;

    /// <summary>
    /// Highest seq a client may report. The seq only ever rises, so one report carrying a huge value
    /// (a bug or a replay; it still needs the arm token) would make every later, honest report a
    /// Duplicate and freeze the stored round for the rest of the raid. A real raid reports a few
    /// hundred times at most.
    /// </summary>
    internal const int MaxTacticalSeq = Protocol.TacticalMaxSeq;

    /// <summary>
    /// Stores the round a solo Tactical client reports, so the gear band of the next generation
    /// requests follows it. Bound to the exact live raid: the entry of the request's session
    /// must be InRaid within the live deadline, carry exactly this arm token (non-empty), run
    /// Tactical and not be a protected PitFireTeam raid; the round must be 1..999 and the seq
    /// 1..<see cref="MaxTacticalSeq"/>. Anything else is <see cref="TacticalRoundReportResult.Refused"/> and changes nothing.
    ///
    /// <paramref name="seq"/> is the order. A seq that is not above the stored one is a
    /// <see cref="TacticalRoundReportResult.Duplicate"/> (a resend, or a late older request) and
    /// changes nothing; the round itself is NOT monotonic, so a report of round 1 with a higher seq
    /// is applied. <paramref name="applies"/> says whether the server writes a Tactical stage band
    /// for this raid at all (the map's tier scaling is on); a raid whose map opted out is accepted
    /// and not applying, so the client can stop expecting a band without any warning. The stored
    /// round and seq are echoed whichever way the call ends: the client trusts them over its own.
    /// </summary>
    internal TacticalRoundReportResult TryReportTacticalRound(
        MongoId sessionId,
        string? armToken,
        int round,
        int seq,
        out int storedRound,
        out int storedSeq,
        out bool applies,
        out string? refusal)
    {
        storedRound = 1;
        storedSeq = 0;
        applies = false;
        refusal = null;
        lock (_lock)
        {
            if (!_sessions.TryGetValue(sessionId.ToString(), out var entry) || !IsLiveRaid(entry))
            {
                // FinalizingEnd gets its own reason: AbortNativeEndFinalization returns the same entry
                // to InRaid with its round kept, so a client may treat this refusal as transient
                // instead of as "no raid" (which ends reporting for the rest of the raid).
                refusal = entry?.State == ArenaSessionState.FinalizingEnd
                    ? Protocol.TacticalRoundRaidEndingRefusal
                    : "no live Arena raid";
                return TacticalRoundReportResult.Refused;
            }

            storedRound = entry.TacticalRound;
            storedSeq = entry.TacticalReportSeq;
            if (string.IsNullOrEmpty(armToken)
                || !string.Equals(entry.ArmToken, armToken, StringComparison.Ordinal))
            {
                refusal = "arm token did not match";
                return TacticalRoundReportResult.Refused;
            }

            if (!ArenaDifficultyPolicy.IsTacticalMode(entry.Mode) || entry.ProtectPitFireTeam)
            {
                refusal = "not a solo Tactical raid";
                return TacticalRoundReportResult.Refused;
            }

            if (round < 1 || round > MaxTacticalRound || seq < 1 || seq > MaxTacticalSeq)
            {
                refusal = "round or seq out of range";
                return TacticalRoundReportResult.Refused;
            }

            ArenaMapConfig? map = null;
            applies = entry.Map != null
                && ArenaContext.Config.Maps.TryGetValue(entry.Map, out map)
                && map.ScaleBotTier;
            if (seq <= entry.TacticalReportSeq)
                return TacticalRoundReportResult.Duplicate;

            entry.TacticalRound = round;
            entry.TacticalReportSeq = seq;
            storedRound = round;
            storedSeq = seq;
            if (applies && map != null)
            {
                logger.Debug(
                    $"[ArenaMode] Tactical round {round} reported (seq {seq}); gear level "
                    + $"{ArenaDifficultyPolicy.TacticalGearLevel(entry.Difficulty, map.BotTierStartLevel, map.BotTierEndLevel, round)} "
                    + $"on {entry.Map}, step={ArenaDifficultyPolicy.ToWire(entry.Difficulty)}.");
            }
            return TacticalRoundReportResult.Accepted;
        }
    }

    internal bool IsCurrentBotTierIdentity(BotTierIdentity identity)
    {
        lock (_lock)
        {
            return _sessions.TryGetValue(identity.Session, out var entry)
                && ReferenceEquals(entry, identity.Entry)
                && IsLiveRaid(entry)
                && !entry.ProtectPitFireTeam
                && entry.InRaidAtUtc == identity.StartedAt
                && string.Equals(entry.ArmToken, identity.Arm, StringComparison.Ordinal)
                && string.Equals(entry.Map, identity.Map, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>
    /// Bind final bot equipment to an exact live Team DM raid. The arm token
    /// is captured before synchronous generation and rechecked afterwards so
    /// a delayed result cannot acquire a later raid's equipment policy.
    /// Protected PFT equipment is deliberately outside this contract.
    /// </summary>
    public bool TryGetTeamDeathmatchBotContext(MongoId sessionId, string? location, out string? identity)
    {
        identity = null;
        if (string.IsNullOrEmpty(location))
            return false;
        lock (_lock)
        {
            if (!_sessions.TryGetValue(sessionId.ToString(), out var entry)
                || !IsLiveRaid(entry)
                || entry.ProtectPitFireTeam
                || !ArenaPopulationPolicy.IsIndependentTeam(entry.Mode)
                || !string.Equals(entry.Map, location, StringComparison.OrdinalIgnoreCase)
                || string.IsNullOrEmpty(entry.ArmToken))
                return false;
            identity = entry.ArmToken;
            return true;
        }
    }

    /// <summary>
    /// Whether a request belongs to the live Arena raid of exactly this session on this map: every mode, with
    /// or without a protected team. For diagnostics that only read (ArenaBotWeaponMagazinePatch); whatever
    /// changes a bot binds through the narrower contexts above. <paramref name="raid"/> is the same for every
    /// request of one raid and differs from every other raid's.
    /// </summary>
    internal bool TryGetLiveRaid(MongoId sessionId, string? location, out string? mode, out string? raid)
    {
        mode = null;
        raid = null;
        if (string.IsNullOrEmpty(location))
            return false;
        lock (_lock)
        {
            if (!_sessions.TryGetValue(sessionId.ToString(), out var entry)
                || !IsLiveRaid(entry)
                || !string.Equals(entry.Map, location, StringComparison.OrdinalIgnoreCase))
                return false;
            mode = entry.Mode;
            raid = entry.ArmToken + "@" + entry.InRaidAtUtc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return true;
        }
    }

    /// <summary>
    /// Resolve the mode and ownership together. A map id alone can match an
    /// ordinary raid or another player's session; only this exact live clone
    /// may receive a mode-specific hostility policy.
    /// </summary>
    public bool TryGetStashedCloneMode(object candidate, out string? mode)
        => TryGetStashedCloneMode(candidate, out mode, out _);

    /// <summary>
    /// Read mode and its frozen Deathmatch relation under one ownership lock.
    /// A same-map object or later ordinary raid never inherits this override.
    /// </summary>
    public bool TryGetStashedCloneMode(object candidate, out string? mode, out string? deathmatchHostility)
    {
        mode = null;
        deathmatchHostility = null;
        if (candidate == null)
            return false;

        lock (_lock)
        {
            foreach (var entry in _sessions.Values)
            {
                if (IsLiveRaid(entry) && ReferenceEquals(entry.LocationClone, candidate))
                {
                    mode = entry.Mode;
                    deathmatchHostility = entry.DeathmatchHostility;
                    return true;
                }
            }
        }

        return false;
    }

    public bool AnyInRaidOnMap(string? location)
    {
        if (location == null)
            return false;

        lock (_lock)
        {
            foreach (var entry in _sessions.Values)
            {
                // Same staleness guard: a crashed raid must not keep raising the
                // bot cap for every ordinary raid on this map afterwards.
                if (IsLiveRaid(entry)
                    && string.Equals(entry.Map, location, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }
    }

    public (ArenaSessionState state, string? map, string? mode) GetStatus(MongoId sessionId)
    {
        lock (_lock)
        {
            if (_sessions.TryGetValue(sessionId.ToString(), out var entry))
                return (entry.State, entry.Map, entry.Mode);

            return (ArenaSessionState.Idle, null, null);
        }
    }

    public string GetKits(MongoId sessionId)
    {
        lock (_lock)
        {
            if (!_sessions.TryGetValue(sessionId.ToString(), out var entry) || !CanServeWeaponCatalog(entry))
                return ArenaContext.KitsJson;
            EnsureWeaponCatalogsLocked(entry);
            return entry.KitsJson!;
        }
    }

    public string GetLadder(MongoId sessionId, bool redraw = false)
    {
        lock (_lock)
        {
            if (!_sessions.TryGetValue(sessionId.ToString(), out var entry) || !CanServeWeaponCatalog(entry))
                return ArenaContext.LadderJson;
            EnsureWeaponCatalogsLocked(entry);
            if (redraw && entry.State == ArenaSessionState.InRaid)
                entry.LadderJson = LadderPicker.Redraw(entry.LadderPoolJson ?? ArenaContext.LadderJson,
                    entry.LadderRungs, message => logger.Debug(message), ArenaContext.WeaponVariants,
                    ArenaContext.Config.ExcludedTemplates, message => logger.Warning(message));
            return entry.LadderJson ?? ArenaContext.LadderJson;
        }
    }

    private static bool CanServeWeaponCatalog(SessionEntry entry)
        => entry.State == ArenaSessionState.InRaid
           || (entry.State == ArenaSessionState.Armed
               && (DateTime.UtcNow - entry.ArmedAtUtc).TotalSeconds <= ArenaContext.Config.ArmedFlagTtlSeconds);

    private void EnsureWeaponCatalogsLocked(SessionEntry entry)
    {
        if (entry.KitsJson != null && entry.LadderJson != null) return;
        // Exact session ownership already checked by the caller. Freeze before
        // loading-screen preload and retain through Armed -> InRaid and reloads.
        entry.KitsJson = ArenaContext.KitsJson;
        entry.LadderPoolJson = ArenaContext.LadderJson;
        entry.LadderRungs = ArenaContext.Config.GunGameRungs;
        if (ArenaContext.WeaponVariants is { } variants)
        {
            try
            {
                variants.Exclude(ArenaTemplateEligibility.ExclusionSet(ArenaContext.Config.ExcludedTemplates));
                entry.KitsJson = variants.CreateCatalog(entry.KitsJson, Random.Shared.Next(), out var report);
                logger.Debug(ArenaWeaponVariants.Summarize("kit", report));
            }
            catch (Exception ex)
            { logger.Warning($"[ArenaMode] Kit attachment draw failed ({ex.Message}); authored builds retained."); }
        }
        // Protected 5v5 uses the PMC entry loadout, never catalog supplies.
        // Freeze requests before loading-screen preload, together with the
        // weapons; re-reading the catalog or advancing Gun Game does not refill.
        if (!entry.ProtectPitFireTeam && ArenaKitSupplies.Current is { } supplies)
        {
            try
            {
                entry.KitsJson = supplies.CreateCatalog(entry.KitsJson, out int added);
                logger.Debug($"[ArenaMode] Kit supplies: {added} optional grenade requests; native rig/pocket space decides at kit build.");
            }
            catch (Exception ex)
            { logger.Warning($"[ArenaMode] Optional kit supplies unavailable ({ex.Message}); existing kit contents retained."); }
        }
        entry.LadderJson = LadderPicker.Redraw(entry.LadderPoolJson, entry.LadderRungs,
            message => logger.Debug(message), ArenaContext.WeaponVariants, ArenaContext.Config.ExcludedTemplates,
            message => logger.Warning(message));
    }
}
