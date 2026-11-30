using System;
using System.Reflection;
using System.Threading.Tasks;

namespace EFT
{
    public enum ESideType { Pmc, Savage, Random }
    public enum EPlayerSide { Usec, Bear, Savage }
    public enum EDateTime { CURR, PAST }
    [Flags] public enum ELocationTransition { None = 0, Common = 1, Event = 2 }
    public class RaidSettings
    {
        public ESideType Side;
        public bool IsPmc => Side == ESideType.Pmc;
        public JsonType.LocationSettings.Location SelectedLocation;
        public EDateTime SelectedDateTime;
        public ELocationTransition transitionType;
        public string KeyId;
    }
    public class LocalRaidSettings
    {
        public string location;
        public string serverId;
        public ESideType playerSide;
        public ELocationTransition transitionType;
    }
    public class Profile
    {
        public string Id = "0123456789abcdef01234567";
        public ProfileInfo Info = new();
    }
    public class ProfileInfo { public EPlayerSide Side = EPlayerSide.Usec; }
    public class EftClientBackendSession
    {
        public Profile Profile = new();
        // Lets a check emulate Harmony's re-entrant call (the post-raid settle wait's second pass); unset, as before, it throws.
        public Func<LocalRaidSettings, Task<JsonType.LocalSettings>> OnLocalRaidStarted;
        public Task<JsonType.LocalSettings> LocalRaidStarted(LocalRaidSettings settings)
            => OnLocalRaidStarted != null ? OnLocalRaidStarted(settings) : throw new NotSupportedException();
    }
    public static class InGameStatus { public static bool InRaid; }
}
namespace JsonType
{
    public class LocalSettings { public string serverId; }
    public class LocationSettings { public class Location { public string Id; } }
}
namespace SPT.Reflection.Patching
{
    public abstract class ModulePatch { protected abstract MethodBase GetTargetMethod(); public void Enable() { } }
    public class PatchPrefixAttribute : Attribute { }
    public class PatchPostfixAttribute : Attribute { }
}
namespace SPT.Common.Http
{
    public sealed class TestHttpClient
    {
        public Task<byte[]> GetAsync(string route)
        {
            RequestHandler.LowLevelGetCount++;
            RequestHandler.LastLowLevelGetRoute = route;
            return Task.FromResult(System.Text.Encoding.UTF8.GetBytes(RequestHandler.Get(route)));
        }
    }

    public static class RequestHandler
    {
        public static Func<string, string, string> Post = (route, body) => "{\"disarmed\":true}";
        public static Func<string, string> Get = route => route == ArenaMode.Shared.Protocol.StatusRoute
            ? "{\"state\":\"Armed\",\"armToken\":\"test-arm-token\"}"
            : "{\"version\":\"test\"}";
        public static readonly TestHttpClient HttpClient = new();
        public static int PostCount, StartCount, WrapperGetCount, LowLevelGetCount;
        public static string LastPostRoute, LastPostBody, LastLowLevelGetRoute;
        public static string GetJson(string route)
        {
            WrapperGetCount++;
            return Get(route);
        }
        public static string PostJson(string route, string body)
        {
            LastPostRoute = route;
            LastPostBody = body;
            PostCount++;
            if (route == ArenaMode.Shared.Protocol.RaidStartRoute) StartCount++;
            return Post(route, body);
        }
    }
}
namespace Redeploy.Core.Compat { public static class FikaCompatCheck { public static bool IsFikaLoaded; } }
namespace ArenaMode.Compat
{
    // The real optional adapter has its own contract/lease tests. These delegates
    // expose only its menu boundary; absent Cola remains a no-op by default.
    internal static class ArenaTarkovaColaCompat
    {
        internal static Func<string> BeforeArm;
        internal static Action<string, string, int> AcceptedArm;
        internal static Action End;
        internal static string PrepareForArm() => BeforeArm?.Invoke();
        internal static void PrepareRaid(string profile, string mode, int epoch) => AcceptedArm?.Invoke(profile, mode, epoch);
        internal static void EndRaid() => End?.Invoke();
    }
}
namespace ArenaMode.Bots
{
    internal static class ArenaBotSpawnPatches { internal static bool SoloPopulationReady = true; }
    // Native Harmony installation is an external dependency of this menu-only
    // harness. The Equator runtime harness verifies the real spawn implementation.
    internal static class ArenaTeamBoxRuntime { internal static bool IsReady = true; }
}
namespace ArenaMode
{
    public static class Plugin { public static TestLogger ModLogger = new(); }
    public class TestLogger
    {
        public int WarningCount;
        public string LastWarning;
        public int InfoCount;
        public string LastInfo;
        public void LogInfo(object value)
        {
            InfoCount++;
            LastInfo = value?.ToString();
        } public void LogDebug(object value)
        {
            InfoCount++;
            LastInfo = value?.ToString();
        }
        public void LogWarning(object value)
        {
            WarningCount++;
            LastWarning = value?.ToString();
        }
        public string LastError;
        public void LogError(object value) { LastError = value?.ToString(); }
    }
}
namespace ArenaMode.Config
{
    public class Entry<T> { public T Value; }
    public static class Settings
    {
        public static Entry<string> GameMode = new() { Value = "endless" };
        public static Entry<string> TeamDeathmatchArea = new() { Value = ArenaMode.Shared.ArenaAreaCatalog.FullMapId };
        public static Entry<int> TeamDeathmatchSize = new() { Value = 5 };
        public static Entry<string> TeamDeathmatchSide = new() { Value = "Profile" };
            public static Entry<ArenaMode.Shared.ArenaDifficultyStep> DifficultyStep = new() { Value = ArenaMode.Shared.ArenaDifficultyStep.Maximum };
        public static Entry<int> AreaTeamSize = new() { Value = 2 };
        public static bool TrySelectAreaTeamSize(int size)
        { if (RefuseAreaWrite || size < 2 || size > 5) return false; AreaTeamSize.Value = size; return true; }
        public static bool RefuseAreaWrite;
        public static int AreaChanges;
        public static bool TrySelectArea(string area)
        {
            if (RefuseAreaWrite) return false;
            if (area != TeamDeathmatchArea.Value) { AreaChanges++; TeamDeathmatchArea.Value = area; }
            return true;
        }
        public static bool FreeForAll = true;
        public static ArenaMode.Modes.DeathmatchOptions FreezeDeathmatchRules() => new(0, 0, 0, FreeForAll, 15, true);
        public static string SelectedGameModeId
            => ArenaMode.Modes.ArenaModeCatalog.NormalizeId(GameMode.Value);
        public static string Allowlist = ArenaMode.Shared.ArenaMapCatalog.DefaultClientAllowlist;
        public static bool IsArenaMap(string map) => ArenaMode.Shared.ArenaMapCatalog.AllowlistContains(Allowlist, map);
    }
    public static class SettingsSync { public static Action OnSync; public static void SyncNow() { OnSync?.Invoke(); } }
    public static class ArenaParticipantSettings
    {
        public static int? Override;
        public static int Get(string map, string mode)
            => Override ?? ArenaMode.Shared.ArenaParticipantPolicy.DefaultTotal(map, mode);
    }
}
namespace ArenaMode.Audio
{
    public static class AnnouncerService
    {
        public static int EnsureLoadedCalls;
        public static void EnsureLoaded() => EnsureLoadedCalls++;
    }
}
namespace ArenaMode.Shared { public class ClientSettingsSchema { } }
namespace ArenaMode.Kits { public static class KitBundlePreloader { public static void DiscardRaidStart(string reason) { } public static void BeginRaidStart() { } } public static class KitCatalog { public static void Preload() { } } }
namespace ArenaMode.Kits
{
    public static class TacticalTeamKitEntry
    {
        public sealed class Request { }
        public static Func<Task> Issue = () => Task.CompletedTask;
        public static bool FailCapture;
        public static Request CaptureRequest(object profile, string map) => FailCapture ? throw new InvalidOperationException("capture fault") : new();
        public static Task IssueAsync(object request, Func<object> profile) => Issue();
    }
}
namespace ArenaMode.Session
{
    public static class ArenaClientConfig
    {
        public static bool Refresh() => true;
        public static Func<string, bool> Enabled = ArenaMode.Config.Settings.IsArenaMap;
        public static bool IsMapEnabledOnServer(string map) => Enabled(map);
    }
    public static class ArenaSession
    {
        public static int ArmEpoch;
        public static bool ArmedForNextRaid;
        public static string ArmedMode;
        public static ArenaMode.Modes.DeathmatchOptions FrozenDeathmatch;
        public static int? Participants;
        public static bool ParticipantBosses;
        public static void MarkArmed(string map, string mode, ArenaMode.Modes.DeathmatchOptions deathmatch = null,
            int? participants = null, bool participantBosses = false, string teamSide = null,
            string localProfileId = null, EFT.EPlayerSide? nativeSide = null,
            ArenaMode.Shared.ArenaDifficultyStep difficulty = ArenaMode.Shared.ArenaDifficultyStep.Maximum)
        {
            ArmEpoch++;
            ArenaTeamSideSelection.Capture(mode, teamSide, nativeSide == EFT.EPlayerSide.Usec,
                localProfileId, ArmEpoch, ArenaServerClient.PendingArmToken);
            ArmedForNextRaid = true;
            ArmedMode = mode;
            FrozenDeathmatch = deathmatch;
            Participants = participants;
            ParticipantBosses = participantBosses;
        }
        public static void ClearArmed(string reason)
        {
            ArenaTeamSideSelection.Reset();
            if (!ArmedForNextRaid) return;
            ArenaMode.Compat.ArenaTarkovaColaCompat.EndRaid();
            ArmedForNextRaid = false;
            ArmedMode = null;
            Participants = null;
            ParticipantBosses = false;
            ArenaServerClient.PostRaidCancel();
        }
    }
}

// Reward transport is a separate tested subsystem. These gameplay fixtures
// exercise the real match/mode code without HTTP, file writes or enrollment.
namespace ArenaMode.Session
{
    internal static class ArenaRewardCapture
    {
        internal static void Kill(object kill) { }
        internal static void LocalForfeit(object player) { }
        internal static void Invalidate(string reason) { }
        internal static void FlushFinal() { }
    }
}
