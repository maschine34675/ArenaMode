using System.Reflection;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Utils;

namespace ArenaMode.Tests;

/// <summary>
/// A server logger that records its lines, for the session economy tests. One list per logger, so tests
/// running in parallel cannot see each other's lines. Only public type arguments work (DispatchProxy).
/// </summary>
public class SessionEconomyTestLogger : DispatchProxy
{
    private readonly List<(string Level, string Text)> _entries = [];

    internal static ISptLogger<T> Create<T>() => Create<ISptLogger<T>, SessionEconomyTestLogger>();

    /// <summary>The logged texts of one level ("Warning", "Error", "Info", "Debug"), in order.</summary>
    internal static IReadOnlyList<string> Lines(object logger, string level)
        => ((SessionEconomyTestLogger)logger)._entries.Where(e => e.Level == level).Select(e => e.Text).ToList();

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (args is { Length: > 0 } && args[0] is string text)
            _entries.Add((targetMethod!.Name, text));
        return targetMethod!.ReturnType == typeof(void) || !targetMethod.ReturnType.IsValueType
            ? null : Activator.CreateInstance(targetMethod.ReturnType);
    }
}
