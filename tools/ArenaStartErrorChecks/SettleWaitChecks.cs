using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using ArenaMode.Config;
using ArenaMode.Modes;
using ArenaMode.Session;
using ArenaMode.Shared;
using EFT;
using JsonType;
using Newtonsoft.Json.Linq;
using SPT.Common.Http;

// The PitFireTeam post-raid wait (docs/reviews/PFT-SETTLE-WAIT-20261130.md) through the REAL Prefix,
// Postfix and ping parser. Harmony is emulated by Call(): Prefix, then the original only when the
// Prefix says so, then Postfix, and a re-entrant LocalRaidStarted (the wait's second pass) goes through
// the same Call(). The stand-in delay is a seam of the production class, so no check sleeps.
internal static class SettleWaitChecks
{
    private static readonly MethodInfo Prefix = typeof(ArenaLocalRaidStartedPatch)
        .GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly MethodInfo Postfix = typeof(ArenaLocalRaidStartedPatch)
        .GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic);
    private const string ProfileId = "fedcba9876543210fedcba98";
    private const string SettlingReason = "PitFireTeam post-raid finalization is still settling; retry shortly";
    private const string Wrapper = "Arena start cancelled to protect your profile.";

    private static int _passes, _originalRuns, _delays, _cancels, _pings;
    private static bool _postfixKeptTask;
    private static string _pingBody;
    private static string _cancelledToken, _requestedToken;
    private static bool _cancelStartFailed;
    private static Func<int, Task> _onDelay;

    internal static void Run(Action<bool, string> need)
    {
        try
        {
            PingParsing(need);
            WaitsThenArms(need);
            CapNeverWaits(need);
            RefusalAfterWaitMatchesTodaysRefusal(need);
            OneShotNoEndlessReEntry(need);
            OrdinaryAndWindowlessStartsKeepTodaysPath(need);
            AbortLeavesNoStart(need);
            NewerNegotiationSupersedesTheWait(need);
        }
        finally { Reset(); }
    }

    private static void PingParsing(Action<bool, string> need)
    {
        Reset();
        // Absent (an older server or no window), a number of the wrong kind, and out-of-range numbers all read as "no offer".
        foreach (string body in new[]
                 {
                     "{\"version\":\"test\"}",
                     "{\"version\":\"test\",\"postRaidSettleMs\":0}",
                     "{\"version\":\"test\",\"postRaidSettleMs\":-4}",
                     "{\"version\":\"test\",\"postRaidSettleMs\":12.5}",
                     "{\"version\":\"test\",\"postRaidSettleMs\":\"9000\"}",
                     "{\"version\":\"test\",\"postRaidSettleMs\":null}",
                     "{\"version\":\"test\",\"postRaidSettleMs\":99999999999999999999}",
                     "{\"version\":\"test\",\"postRaidSettleMs\":3000000000}",
                 })
        {
            _pingBody = body;
            need(ArenaServerClient.RefreshAvailability() && ArenaServerClient.PostRaidSettleRemainingMs == null,
                "a ping without a usable post-raid member offers no wait: " + body);
        }

        _pingBody = "{\"version\":\"test\",\"postRaidSettleMs\":17250}";
        need(ArenaServerClient.RefreshAvailability() && ArenaServerClient.PostRaidSettleRemainingMs == 17250,
            "a positive integer member is read as the remaining milliseconds");
        _pingBody = "{\"version\":\"test\"}";
        need(ArenaServerClient.RefreshAvailability() && ArenaServerClient.PostRaidSettleRemainingMs == null,
            "the next ping without the member drops the earlier countdown");
        _pingBody = "{\"version\":\"test\",\"postRaidSettleMs\":17250}";
        need(ArenaServerClient.RefreshAvailability() && ArenaServerClient.PostRaidSettleRemainingMs == 17250, "fixture re-arms the countdown");
        RequestHandler.Get = _ => throw new InvalidOperationException("server gone");
        need(!ArenaServerClient.RefreshAvailability() && ArenaServerClient.PostRaidSettleRemainingMs == null,
            "a failed ping offers no stale countdown");
    }

    private static void WaitsThenArms(Action<bool, string> need)
    {
        Reset(); Select();
        InGameStatus.InRaid = true;
        _pingBody = Ping(20000);
        var gate = new TaskCompletionSource<bool>();
        _onDelay = n => n == 0 ? gate.Task : Task.CompletedTask;
        var session = Session();
        var settings = Request();
        int starts = RequestHandler.StartCount;

        var outer = Call(session, settings);
        need(!outer.IsCompleted && _passes == 1 && _originalRuns == 0,
            "an Arena start inside the window waits asynchronously instead of running the start");
        need(RequestHandler.StartCount == starts && !ArenaServerClient.HasPendingArm
            && !ArenaSession.ArmedForNextRaid && ArenaServerClient.PendingArmToken == null,
            "nothing is armed or pending while the Arena start waits");
        need(_postfixKeptTask, "the outer Postfix leaves the waiting task alone (no observer wraps it)");
        need(InGameStatus.InRaid && ArenaMenuSelection.IsSelected, "the loading screen state is untouched while waiting");

        _pingBody = "{\"version\":\"test\"}";
        gate.SetResult(true);
        need(outer.Wait(5000) && outer.Status == TaskStatus.RanToCompletion && outer.Result.serverId == "server-1",
            "after the wait the start completes with the original's answer");
        need(_passes == 2 && _originalRuns == 1 && RequestHandler.StartCount == starts + 1 && _delays == 21,
            "the normal start runs exactly once, after remaining time plus margin (21 one-second slices)");
        need(ArenaSession.ArmedForNextRaid && ArenaServerClient.HasPendingArm && _pings == 2,
            "the second pass arms normally and the ping is the only request added per pass");
    }

    private static void CapNeverWaits(Action<bool, string> need)
    {
        Reset(); Select();
        InGameStatus.InRaid = true;
        _pingBody = Ping(60000);
        RequestHandler.Post = Refuse;
        var task = Call(Session(), Request());
        need(_delays == 0 && _passes == 1 && task.IsFaulted,
            "a window beyond the cap is not waited for: today's refusal follows immediately");
        _ = task.Exception;

        Reset(); Select();
        InGameStatus.InRaid = true;
        _pingBody = Ping(ArenaPostRaidSettleWait.CapMs - ArenaPostRaidSettleWait.MarginMs + 1);
        RequestHandler.Post = Refuse;
        task = Call(Session(), Request());
        need(_delays == 0 && task.IsFaulted, "one millisecond over the cap is still refused as today");
        _ = task.Exception;
    }

    private static void RefusalAfterWaitMatchesTodaysRefusal(Action<bool, string> need)
    {
        Reset(); Select();
        InGameStatus.InRaid = true;
        _pingBody = Ping(60000);
        RequestHandler.Post = Refuse;
        var immediate = Call(Session(), Request());
        string today = State();
        need(immediate.IsFaulted && today == "selected=True raid=False pending=False armed=False cancels=1 startFailed=True",
            "fixture: today's refusal leaves the selection, drops the raid flag and cancels the exact arm");
        _ = immediate.Exception;

        Reset(); Select();
        InGameStatus.InRaid = true;
        _pingBody = Ping(20000);
        RequestHandler.Post = Refuse;
        var waited = Call(Session(), Request());
        string message = Unwrap(waited);
        need(waited.IsFaulted, "fixture: the wait ends in the refusal");
        need(message == Wrapper + "\n" + SettlingReason,
            "a wait that ends in the server's refusal shows today's refusal text");
        need(State() == today && _requestedToken == _cancelledToken,
            "a wait that ends in refusal leaves the same state and the same exact cancellation as today's refusal");
    }

    private static void OneShotNoEndlessReEntry(Action<bool, string> need)
    {
        Reset(); Select();
        InGameStatus.InRaid = true;
        _pingBody = Ping(20000); // the server keeps reporting a window on every ping
        RequestHandler.Post = Refuse;
        var task = Call(Session(), Request());
        _ = Unwrap(task);
        need(_passes == 2 && _delays == 21,
            "the second pass never waits again: two passes, one wait, then today's refusal");
    }

    private static void OrdinaryAndWindowlessStartsKeepTodaysPath(Action<bool, string> need)
    {
        // Ordinary raid: the selection is not Arena. An earlier ping (the menu's) left a countdown behind.
        Reset();
        InGameStatus.InRaid = true;
        _pingBody = Ping(20000);
        need(ArenaServerClient.RefreshAvailability() && ArenaServerClient.PostRaidSettleRemainingMs == 20000, "fixture: countdown cached");
        _pings = 0;
        int starts = RequestHandler.StartCount;
        var task = Call(Session(), Request());
        need(_passes == 1 && _originalRuns == 1 && _delays == 0 && task.Status == TaskStatus.RanToCompletion
            && RequestHandler.StartCount == starts && _pings == 0,
            "an ordinary raid never waits and adds no request");

        // Arena start with no window (and an older server without the member): today's path, one ping.
        Reset(); Select();
        InGameStatus.InRaid = true;
        _pingBody = "{\"version\":\"test\"}";
        task = Call(Session(), Request());
        need(_passes == 1 && _originalRuns == 1 && _delays == 0 && _pings == 1 && ArenaSession.ArmedForNextRaid,
            "an Arena start without a window arms at once with the ping it always made");

        // Fika loaded: Arena is refused before any ping, the wait is never considered.
        Reset(); Select();
        InGameStatus.InRaid = true;
        Redeploy.Core.Compat.FikaCompatCheck.IsFikaLoaded = true;
        try
        {
            _pingBody = Ping(20000);
            var fika = Call(Session(), Request());
            need(_delays == 0 && fika.IsFaulted && _pings == 0, "Arena with Fika is refused before any wait or ping");
            _ = fika.Exception;
        }
        finally { Redeploy.Core.Compat.FikaCompatCheck.IsFikaLoaded = false; }
    }

    private static void AbortLeavesNoStart(Action<bool, string> need)
    {
        // The loading screen's raid flag is gone while the wait runs (EFT's own back-out signal).
        Reset(); Select();
        InGameStatus.InRaid = true;
        _pingBody = Ping(20000);
        var gate = new TaskCompletionSource<bool>();
        _onDelay = n => n == 0 ? gate.Task : Task.CompletedTask;
        int starts = RequestHandler.StartCount;
        var outer = Call(Session(), Request());
        need(!outer.IsCompleted, "fixture: the wait is running");
        InGameStatus.InRaid = false;
        gate.SetResult(true);
        string message = Unwrap(outer);
        need(outer.IsFaulted && message.Contains("cancelled while waiting"),
            "an aborted wait ends the start task with a cancellation");
        need(_passes == 1 && _originalRuns == 0 && RequestHandler.StartCount == starts
            && !ArenaServerClient.HasPendingArm && !ArenaSession.ArmedForNextRaid,
            "an aborted wait never starts, arms or leaves an uncertain arm");

        // The Arena selection ends during the wait.
        Reset(); Select();
        InGameStatus.InRaid = true;
        _pingBody = Ping(20000);
        gate = new TaskCompletionSource<bool>();
        _onDelay = n => n == 0 ? gate.Task : Task.CompletedTask;
        starts = RequestHandler.StartCount;
        outer = Call(Session(), Request());
        ArenaMenuSelection.EndFlow();
        gate.SetResult(true);
        _ = Unwrap(outer);
        need(outer.IsFaulted && _passes == 1 && RequestHandler.StartCount == starts && !InGameStatus.InRaid,
            "an Arena selection that ended during the wait cancels it and drops the raid flag like the refusal");
    }

    private static void NewerNegotiationSupersedesTheWait(Action<bool, string> need)
    {
        Reset(); Select();
        InGameStatus.InRaid = true;
        _pingBody = Ping(20000);
        var gate = new TaskCompletionSource<bool>();
        _onDelay = n => n == 0 ? gate.Task : Task.CompletedTask;
        var first = Call(Session(), Request());
        need(!first.IsCompleted, "fixture: the first start is waiting");

        // Another raid negotiation begins (here an Arena one with no window left) and arms normally.
        _pingBody = "{\"version\":\"test\"}";
        var second = Call(Session(), Request());
        need(second.Status == TaskStatus.RanToCompletion && ArenaServerClient.HasPendingArm && ArenaSession.ArmedForNextRaid,
            "fixture: the newer negotiation armed");
        string armToken = ArenaServerClient.PendingArmToken;
        int starts = RequestHandler.StartCount, passes = _passes;

        gate.SetResult(true);
        _ = Unwrap(first);
        need(first.IsFaulted && _passes == passes && RequestHandler.StartCount == starts,
            "a wait superseded by a newer negotiation ends without a second start (no double start)");
        need(ArenaServerClient.HasPendingArm && ArenaSession.ArmedForNextRaid && ArenaServerClient.PendingArmToken == armToken
            && InGameStatus.InRaid && _cancels == 0,
            "the superseded wait leaves the newer negotiation's arm, flag and tokens alone");
    }

    // ---- fixture ----

    private static string Ping(int ms) => "{\"version\":\"test\",\"postRaidSettleMs\":" + ms + "}";

    private static string Refuse(string route, string body)
    {
        if (route == Protocol.RaidStartRoute)
        {
            _requestedToken = JObject.Parse(body)["requestId"].Value<string>();
            return new JObject { ["armed"] = false, ["reason"] = SettlingReason }.ToString();
        }
        return Cancel(route, body);
    }

    private static string Cancel(string route, string body)
    {
        if (route == Protocol.RaidCancelRoute)
        {
            _cancels++;
            var payload = JObject.Parse(body);
            _cancelledToken = payload["armToken"].Value<string>();
            _cancelStartFailed = payload["startFailed"].Value<bool>();
        }
        return "{\"disarmed\":true}";
    }

    private static string Accept(string route, string body)
    {
        if (route != Protocol.RaidStartRoute) return Cancel(route, body);
        var payload = JObject.Parse(body);
        return new JObject
        {
            ["armed"] = true, ["armToken"] = payload["requestId"], ["difficulty"] = payload["difficulty"],
            ["participants"] = payload["participants"], ["participantBosses"] = false,
            ["deathmatchHostility"] = payload["deathmatchHostility"]
        }.ToString();
    }

    private static string State()
        => $"selected={ArenaMenuSelection.IsSelected} raid={InGameStatus.InRaid} pending={ArenaServerClient.HasPendingArm} "
           + $"armed={ArenaSession.ArmedForNextRaid} cancels={_cancels} startFailed={_cancelStartFailed}";

    private static string Unwrap(Task<LocalSettings> task)
    {
        try { task.Wait(5000); return "completed"; }
        catch (AggregateException ex)
        {
            Exception inner = ex.InnerException;
            string text = inner.Message ?? "";
            while (inner.InnerException != null)
            {
                inner = inner.InnerException;
                text += "\n" + inner.Message;
            }
            return text;
        }
    }

    private static EftClientBackendSession Session()
    {
        var session = new EftClientBackendSession { Profile = new Profile { Id = ProfileId } };
        session.OnLocalRaidStarted = settings => Call(session, settings);
        return session;
    }

    private static Task<LocalSettings> Call(EftClientBackendSession session, LocalRaidSettings settings)
    {
        _passes++;
        if (_passes > 4)
            return Task.FromException<LocalSettings>(new InvalidOperationException("runaway re-entry"));
        object[] args = { session, settings, null };
        bool runOriginal = (bool)Prefix.Invoke(null, args);
        var result = (Task<LocalSettings>)args[2];
        if (runOriginal)
        {
            _originalRuns++;
            return Task.FromResult(new LocalSettings { serverId = "server-1" });
        }

        // The original is skipped; Postfix still runs on the Prefix's own task (Harmony semantics).
        object[] post = { session, settings, result };
        Postfix.Invoke(null, post);
        _postfixKeptTask = ReferenceEquals(post[2], result);
        return (Task<LocalSettings>)post[2];
    }

    private static LocalRaidSettings Request() => new()
    { location = "factory4_day", playerSide = ESideType.Pmc, transitionType = ELocationTransition.Common };

    private static void Select()
    {
        var settings = new RaidSettings { Side = ESideType.Pmc };
        ArenaMenuSelection.Begin(new object(), settings);
        ArenaMenuSelection.Select();
        settings.SelectedLocation = new LocationSettings.Location { Id = "factory4_day" };
        settings.transitionType = ELocationTransition.Common;
    }

    private static void Reset()
    {
        _passes = _originalRuns = _delays = _cancels = _pings = 0;
        _postfixKeptTask = false;
        _cancelledToken = _requestedToken = null;
        _cancelStartFailed = false;
        _onDelay = null;
        _pingBody = "{\"version\":\"test\"}";
        RequestHandler.Post = Accept;
        RequestHandler.Get = route =>
        {
            if (route == Protocol.StatusRoute) return "{\"state\":\"Idle\"}";
            if (route == Protocol.PingRoute) { _pings++; return _pingBody; }
            return "{\"version\":\"test\"}";
        };
        ArenaPostRaidSettleWait.RevokeOnePass();
        ArenaPostRaidSettleWait.StatusSink = null;
        ArenaPostRaidSettleWait.DelayAsync = _ =>
        {
            int n = _delays++;
            return _onDelay != null ? _onDelay(n) : Task.CompletedTask;
        };
        ArenaSession.ClearArmed("settle fixture reset");
        ArenaMenuSelection.EndFlow();
        ArenaMenuSelection.RegisterCompatibilityAdmission(null);
        ArenaMenuSelection.RegisterCompatibilityCleanup(null);
        ArenaMenuSelection.RegisterTeamArenaQuery(null);
        foreach (string name in new[] { "_pendingArmToken", "_activeArmToken", "_boundNativeEndIdentity", "_ordinaryStartIdentity", "_ordinaryNativeEndIdentity" })
            typeof(ArenaServerClient).GetField(name, BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, null);
        foreach (string name in new[] { nameof(ArenaServerClient.HasPendingArm), nameof(ArenaServerClient.HasPendingEnd) })
            typeof(ArenaServerClient).GetProperty(name).GetSetMethod(true).Invoke(null, new object[] { false });
        typeof(ArenaServerClient).GetField("_initialStateReconciled", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, true);
        typeof(ArenaServerClient).GetField("_ordinaryRaidConfirmed", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, false);
        Settings.GameMode.Value = ArenaModeCatalog.ZombieId;
        Settings.TeamDeathmatchArea.Value = ArenaAreaCatalog.FullMapId;
        SettingsSync.OnSync = null;
        ArenaParticipantSettings.Override = null;
        InGameStatus.InRaid = false;
    }
}
