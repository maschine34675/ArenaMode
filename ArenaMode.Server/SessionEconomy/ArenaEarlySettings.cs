using System.Text.Json;
using ArenaMode.Server.Services;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Helpers.Server;
using SPTarkov.Server.Core.Models.Utils;

namespace ArenaMode.Server.SessionEconomy;

/// <summary>
/// What the session economy's load steps need from config.json.
/// </summary>
/// <param name="SessionEconomy">The "sessionEconomy" section; all switches off when the file gives none.</param>
/// <param name="ExcludedTemplates">The "excludedTemplates" list as configured (or the default list). Pass it
/// through <c>ArenaTemplateExclusions.ExclusionSet</c>, which adds the ids no configuration can remove.</param>
internal sealed record ArenaEarlySettings(ArenaSessionEconomyConfig SessionEconomy, IReadOnlyList<string> ExcludedTemplates);

/// <summary>The settings of this server start, for the load steps. An interface so that tests can set them.</summary>
internal interface IArenaEarlySettings
{
    /// <summary>The same answer for every caller of one server process. Never throws.</summary>
    ArenaEarlySettings Read();
}

/// <summary>
/// Reads the mod folder's config/config.json for the steps that run before ConfigLoader (PostLoad+100), when
/// ArenaContext.Config is still the default object and ConfigStore does not know the folder yet. It only
/// reads: it never writes, tops up or creates the file and never initializes ConfigStore, which all stays
/// ConfigLoader's. It parses the whole file with ConfigStore's options, so a file that ConfigStore cannot
/// read is unreadable here too.
///
/// A missing file, section or key gives the default. A file that cannot be read or parsed turns every switch
/// off and is reported as one Warning.
///
/// Singleton: the file is read once, so two steps can never act on two different answers.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class ArenaEarlySettingsReader(ModHelper modHelper, ISptLogger<ArenaEarlySettingsReader> logger)
    : IArenaEarlySettings
{
    // Tests: the file to read; null is config/config.json in the mod folder.
    internal Func<string>? ConfigFile { get; init; }
    private readonly object _sync = new();
    private ArenaEarlySettings? _read;

    ArenaEarlySettings IArenaEarlySettings.Read() => Read();

    /// <summary>
    /// The settings of this process. The first call reads the file and keeps the answer; later calls return it
    /// without touching the disk. Side effect: one Warning when the file exists and cannot be read.
    /// </summary>
    internal ArenaEarlySettings Read()
    {
        lock (_sync)
            return _read ??= ReadFile();
    }

    private ArenaEarlySettings ReadFile()
    {
        try
        {
            var file = ConfigFile?.Invoke() ?? Path.Combine(
                modHelper.GetAbsolutePathToModFolder(typeof(ArenaEarlySettingsReader).Assembly), "config", "config.json");
            if (!File.Exists(file))
                return From(new ArenaModeConfig());

            var config = JsonSerializer.Deserialize<ArenaModeConfig>(File.ReadAllText(file), ConfigStore.ReadOptions)
                ?? throw new JsonException("the file holds no object");
            return From(config);
        }
        catch (Exception exception)
        {
            logger.Warning("[ArenaMode] Session economy stays off for this start: config/config.json could not be "
                + $"read ({exception.GetType().Name}: {exception.Message}).");
            var defaults = new ArenaModeConfig();
            return new ArenaEarlySettings(new ArenaSessionEconomyConfig { ArenaShops = false }, defaults.ExcludedTemplates);
        }
    }

    private static ArenaEarlySettings From(ArenaModeConfig config)
        => new(config.SessionEconomy, config.ExcludedTemplates ?? []);
}
