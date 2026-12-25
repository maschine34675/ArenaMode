using ArenaMode.Server.SessionEconomy;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Utils;

namespace ArenaMode.Tests;

/// <summary>
/// The session economy's gate against a folder that owns nothing: a marker is not an ownership, and a failure
/// while asking is a no. The yes side needs a really acquired lease and sits with the fixture that makes one
/// (RewardOfflineSessionTests.SessionEconomy.cs).
/// </summary>
public sealed class SessionEconomyGateTests
{
    [Fact]
    public void ALoneMarkerWithAnOfflineSessionIdDoesNotOpenTheGate()
    {
        var folder = Path.Combine(Path.GetTempPath(), "ArenaMode.SessionEconomyGate", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            // Everything a marker can claim, and no lease: nothing was acquired, so there is no private session.
            File.WriteAllText(Path.Combine(folder, "arena-session.json"),
                "{\"schema\":1,\"offlineSessionId\":\"0123456789abcdef0123456789abcdef\",\"profileId\":\"0123456789abcdef01234567\"}");
            var logger = GateLogger.Create();

            var gate = new ArenaPrivateSessionGate(logger) { Root = () => folder };

            Assert.Null(gate.OwnedProfile());
            Assert.Empty(GateLogger.Warnings(logger));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void AFailureWhileAskingIsANoWithOneWarning()
    {
        var logger = GateLogger.Create();
        var gate = new ArenaPrivateSessionGate(logger) { Root = () => throw new UnauthorizedAccessException("denied") };

        Assert.Null(gate.OwnedProfile());
        Assert.Null(gate.OwnedProfile());

        var warning = Assert.Single(GateLogger.Warnings(logger));
        Assert.StartsWith("[ArenaMode] ", warning, StringComparison.Ordinal);
        Assert.Contains("UnauthorizedAccessException", warning, StringComparison.Ordinal);
    }

    /// <summary>Records what the gate logs; one list per logger, so parallel tests cannot see each other's lines.</summary>
    public class GateLogger : System.Reflection.DispatchProxy
    {
        private readonly List<(string Level, string Text)> _entries = [];

        internal static ISptLogger<ArenaPrivateSessionGate> Create()
            => Create<ISptLogger<ArenaPrivateSessionGate>, GateLogger>();

        internal static IReadOnlyList<string> Warnings(ISptLogger<ArenaPrivateSessionGate> logger)
            => ((GateLogger)(object)logger)._entries.Where(e => e.Level == "Warning").Select(e => e.Text).ToList();

        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            if (args is { Length: > 0 } && args[0] is string text)
                _entries.Add((targetMethod!.Name, text));
            return targetMethod!.ReturnType == typeof(void) || !targetMethod.ReturnType.IsValueType
                ? null : Activator.CreateInstance(targetMethod.ReturnType);
        }
    }
}
