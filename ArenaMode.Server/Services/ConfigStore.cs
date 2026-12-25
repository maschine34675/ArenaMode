using System.Text.Json;
using System.Text.Json.Nodes;
using ArenaMode.Shared;

namespace ArenaMode.Server.Services;

public enum ConfigResult { Success, Busy, Failure }

/// <summary>
/// The one place that reads and writes the mod's config files at runtime, so
/// the web page can change them without the server being restarted.
///
/// That this works at all is a property of the code around it rather than of
/// this class: every consumer of ArenaContext.Config — the location mutator,
/// the hostility patch, the bot cap, the tier ramp, the router and the session
/// service — reads it at the moment it needs it, per raid or per request. None
/// of them snapshots it at load. So reassigning the reference here is the whole
/// mechanism; the next raid picks it up. Values already baked into a running
/// raid's location clone do NOT change, and cannot: the clone is fixed for the
/// raid's duration by design.
///
/// One consumer cannot wait for this class: the session economy's load steps run before ConfigLoader has
/// initialized it, and read config.json themselves, read-only and with <see cref="ReadOptions"/>
/// (SessionEconomy.ArenaEarlySettingsReader).
/// </summary>
public static class ConfigStore
{
    private static readonly object Gate = new();
    private static string _configDir = string.Empty;

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
    };

    // Shared with ArenaEarlySettingsReader, so both read the same file the same way.
    internal static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static string ConfigDir => _configDir;

    /// <summary>Set once by ConfigLoader, which knows the mod folder.</summary>
    public static void Initialize(string configDir) => _configDir = configDir;

    public static string ConfigFile => Path.Combine(_configDir, "config.json");

    /// <summary>
    /// Reads the file, topping up anything a newer version of the mod added, and
    /// writes the repaired file back so the config page shows the same thing the
    /// server is running on.
    /// </summary>
    private static ArenaModeConfig? Deserialize(string json)
    {
        var saved = JsonNode.Parse(json);
        var defaults = JsonSerializer.SerializeToNode(new ArenaModeConfig(), WriteOptions);

        if (FillMissingKeys(saved, defaults))
        {
            try
            {
                File.WriteAllText(ConfigFile, saved!.ToJsonString(WriteOptions));
            }
            catch
            {
                // A read-only config still works — the values are already merged
                // in memory. Only the file stays behind.
            }
        }

        return saved.Deserialize<ArenaModeConfig>(ReadOptions);
    }
    private static string KitsFile => Path.Combine(_configDir, "kits.json");
    private static string LadderFile => Path.Combine(_configDir, "ladder.json");

    /// <summary>Re-reads every config file from disk, discarding unsaved edits.</summary>
    public static ConfigResult Reload(out string message)
    {
        lock (Gate)
        {
            try
            {
                if (string.IsNullOrEmpty(_configDir))
                {
                    message = "Config directory unknown — the mod has not finished loading.";
                    return ConfigResult.Failure;
                }

                var config = File.Exists(ConfigFile)
                    ? Deserialize(File.ReadAllText(ConfigFile))
                    : new ArenaModeConfig();

                if (config == null)
                {
                    message = "config.json could not be parsed — nothing was changed.";
                    return ConfigResult.Failure;
                }

                ArenaContext.Config = config;

                // kits.json carries no prices: KitPricer gave them at load, and a reload has to
                // give them again, or every stock kit reads free in the Tactical shop and the
                // custom-kit cap becomes 0 until the next server start.
                if (File.Exists(KitsFile))
                    ArenaContext.KitsJson = KitPricer.Reprice(File.ReadAllText(KitsFile));

                if (File.Exists(LadderFile))
                    ArenaContext.LadderJson = File.ReadAllText(LadderFile);

                message = $"Reloaded from disk — {config.Maps.Count} map(s).";
                return ConfigResult.Success;
            }
            catch (Exception ex)
            {
                message = $"Reload failed: {ex.Message}";
                return ConfigResult.Failure;
            }
        }
    }

    /// <summary>
    /// Writes the edited config and installs it. Written first, installed second:
    /// a failed write must not leave the running server on a config that is not
    /// on disk, because the next reload would silently undo it.
    /// </summary>
    public static ConfigResult Save(ArenaModeConfig config, out string message)
    {
        lock (Gate)
        {
            try
            {
                if (string.IsNullOrEmpty(_configDir))
                {
                    message = "Config directory unknown — the mod has not finished loading.";
                    return ConfigResult.Failure;
                }

                Directory.CreateDirectory(_configDir);
                File.WriteAllText(ConfigFile, SerializeForWrite(config));
                ArenaContext.Config = config;

                message = "Saved. It takes effect on the next raid — a raid already running keeps the settings it started with.";
                return ConfigResult.Success;
            }
            catch (Exception ex)
            {
                message = $"Save failed: {ex.Message}";
                return ConfigResult.Failure;
            }
        }
    }

    /// <summary>
    /// The text Save writes. A mod that adds map entries to the live config in memory (BEAQO does,
    /// after Reload) must not see them written into config.json by a Save on the config page. So
    /// the WRITTEN copy drops every "maps" key that is no own map, is not in the config.json that is
    /// on disk now, and whose value equals the live entry; an entry the user changed on the page,
    /// one that someone typed into the file by hand and every own map stay. The live config and the
    /// instance that Save installs are never touched. Nothing is dropped when the file cannot be read
    /// or parsed, or when the saved config is the live instance. A missing file counts as a file
    /// with no entries (the first save). Own maps are decided from literal ids only
    /// (ArenaMapCatalog.IsOwnMap).
    /// </summary>
    internal static string SerializeForWrite(ArenaModeConfig config)
    {
        string plain = JsonSerializer.Serialize(config, WriteOptions);
        try
        {
            var live = ArenaContext.Config;
            if (ReferenceEquals(config, live)) return plain;

            var onDisk = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(ConfigFile))
            {
                if (JsonNode.Parse(File.ReadAllText(ConfigFile)) is not JsonObject diskRoot
                    || diskRoot["maps"] is not JsonObject diskMaps)
                    return plain;
                foreach (var entry in diskMaps) onDisk.Add(entry.Key);
            }

            var drop = new List<string>();
            foreach (var (key, value) in config.Maps)
            {
                if (ArenaMapCatalog.IsOwnMap(key) || onDisk.Contains(key)
                    || !live.Maps.TryGetValue(key, out var liveValue)
                    || !string.Equals(JsonSerializer.Serialize(value, WriteOptions),
                        JsonSerializer.Serialize(liveValue, WriteOptions), StringComparison.Ordinal))
                    continue;
                drop.Add(key);
            }
            if (drop.Count == 0) return plain;

            var node = JsonSerializer.SerializeToNode(config, WriteOptions)!.AsObject();
            var mapsNode = node["maps"]!.AsObject();
            foreach (var key in drop) mapsNode.Remove(key);
            return node.ToJsonString(WriteOptions);
        }
        catch
        {
            return plain;
        }
    }

    /// <summary>
    /// Fills in keys the saved file has never heard of, and reports whether it
    /// had to.
    ///
    /// Deserialising alone cannot do this. A field absent from the JSON gets the
    /// C# default, which is right for a top-level setting and WRONG for a
    /// per-map one: the Maps dictionary is replaced wholesale by whatever the
    /// file holds, so a map section written before a field existed silently
    /// keeps the generic default instead of that map's override. The Lab's
    /// hunt-sweep values were the case that surfaced it — an installed config
    /// left the Lab on Factory's numbers with nothing to indicate it.
    ///
    /// User settings are only added, never replaced. The internal optional-map
    /// revision advances after its guarded migration decision.
    /// </summary>
    internal static bool FillMissingKeys(JsonNode? saved, JsonNode? defaults)
    {
        // Evaluate the saved map set before generic repair adds native maps.
        // Each historical default has its own cutoff. In particular, revision 2
        // with no Bay5 is an intentional removal, not an older Equator default.
        bool migrated = false;
        if (saved is JsonObject root && root["maps"] is JsonObject maps
            && defaults is JsonObject defaultRoot && defaultRoot["maps"] is JsonObject)
        {
            int revision = root["optionalMapsRevision"] is JsonValue value && value.TryGetValue<int>(out int stored)
                ? stored : root.ContainsKey("optionalMapsRevision") ? int.MaxValue : 0;
            // Only our own keys decide: a key that a map pack's mod added is none of the defaults'
            // business, stays untouched with its value and must not stop the upgrade.
            bool ExactMapSet(string ids) => maps.Select(x => x.Key).Where(ArenaMapCatalog.IsOwnMap)
                .OrderBy(x => x, StringComparer.Ordinal)
                .SequenceEqual(ids.Split(',').OrderBy(x => x, StringComparer.Ordinal));
            bool nativeDefault = revision <= 0
                && new[] { ArenaMapCatalog.LegacyDefaultClientAllowlist,
                    ArenaMapCatalog.PreviousDefaultClientAllowlist, ArenaMapCatalog.NativeDefaultClientAllowlist }
                    .Any(ExactMapSet);
            bool equatorDefault = revision < 2
                && ExactMapSet(ArenaMapCatalog.EquatorDefaultClientAllowlist);
            bool bay5Default = revision < 3
                && ExactMapSet(ArenaMapCatalog.Bay5DefaultClientAllowlist);
            bool airPitDefault = revision < 4
                && ExactMapSet(ArenaMapCatalog.AirPitDefaultClientAllowlist);
            bool bowlDefault = revision < 5
                && ExactMapSet(ArenaMapCatalog.BowlDefaultClientAllowlist);
            bool icebergDefault = revision < 6
                && ExactMapSet(ArenaMapCatalog.IcebergDefaultClientAllowlist);
            bool autoServiceDefault = revision < 7
                && ExactMapSet(ArenaMapCatalog.AutoServiceDefaultClientAllowlist);
            bool yardDefault = revision < 8
                && ExactMapSet(ArenaMapCatalog.YardDefaultClientAllowlist);

            // Detached defaults retain per-map field repair for existing entries,
            // including explicitly disabled or customized optional entries.
            defaults = defaults.DeepClone();
            if (!maps.ContainsKey(ArenaMapCatalog.EquatorId) && !nativeDefault)
                defaults["maps"]!.AsObject().Remove(ArenaMapCatalog.EquatorId);
            if (!maps.ContainsKey(ArenaMapCatalog.Bay5Id) && !nativeDefault && !equatorDefault)
                defaults["maps"]!.AsObject().Remove(ArenaMapCatalog.Bay5Id);
            if (!maps.ContainsKey(ArenaMapCatalog.AirPitId) && !nativeDefault && !equatorDefault && !bay5Default)
                defaults["maps"]!.AsObject().Remove(ArenaMapCatalog.AirPitId);
            if (!maps.ContainsKey(ArenaMapCatalog.BowlId) && !nativeDefault && !equatorDefault && !bay5Default && !airPitDefault)
                defaults["maps"]!.AsObject().Remove(ArenaMapCatalog.BowlId);
            // Revision 4 without Bowl is an intentional Bowl removal, not an old
            // AirPit default: such a list gains neither Bowl nor Iceberg.
            if (!maps.ContainsKey(ArenaMapCatalog.IcebergId) && !nativeDefault && !equatorDefault && !bay5Default && !airPitDefault
                && !bowlDefault)
                defaults["maps"]!.AsObject().Remove(ArenaMapCatalog.IcebergId);
            // Revision 5 with exactly the Bowl default (Iceberg absent) is an
            // intentional Iceberg removal and gains neither Iceberg nor Chop Shop; a
            // revision-6 list without Chop Shop is an intentional Chop Shop removal.
            // Only the exact Iceberg default below revision 6 gains Chop Shop here.
            if (!maps.ContainsKey(ArenaMapCatalog.AutoServiceId) && !nativeDefault && !equatorDefault && !bay5Default
                && !airPitDefault && !bowlDefault && !icebergDefault)
                defaults["maps"]!.AsObject().Remove(ArenaMapCatalog.AutoServiceId);
            // Revision 6 with exactly the Iceberg default (Chop Shop absent) is an
            // intentional Chop Shop removal and gains neither Chop Shop nor Block; a
            // revision-7 list without Block is an intentional Block removal. Only the
            // exact Chop Shop default below revision 7, and the older exact defaults
            // below their own cutoffs, gain Block (arena_yard) here.
            if (!maps.ContainsKey(ArenaMapCatalog.YardId) && !nativeDefault && !equatorDefault && !bay5Default
                && !airPitDefault && !bowlDefault && !icebergDefault && !autoServiceDefault)
                defaults["maps"]!.AsObject().Remove(ArenaMapCatalog.YardId);
            // Revision 7 with exactly the Chop Shop default (Block absent) is an intentional
            // Block removal and gains none of Block, Fort and Skybridge; a revision-8 list
            // without Fort or Skybridge is an intentional removal of that map. Only the exact
            // Block default below revision 8, the exact Chop Shop default below revision 7
            // and the older exact defaults below their own cutoffs gain Fort (arena_prison)
            // and Skybridge (arena_railwaystation) here, both together.
            foreach (string newMap in new[] { ArenaMapCatalog.PrisonId, ArenaMapCatalog.RailwayStationId })
            {
                if (!maps.ContainsKey(newMap) && !nativeDefault && !equatorDefault && !bay5Default
                    && !airPitDefault && !bowlDefault && !icebergDefault && !autoServiceDefault && !yardDefault)
                    defaults["maps"]!.AsObject().Remove(newMap);
            }
            if (revision < ArenaMapCatalog.OptionalMapsRevision)
            {
                root["optionalMapsRevision"] = ArenaMapCatalog.OptionalMapsRevision;
                migrated = true;
            }
        }
        return FillMissingKeysCore(saved, defaults) || migrated;
    }

    private static bool FillMissingKeysCore(JsonNode? saved, JsonNode? defaults)
    {
        if (saved is not JsonObject savedObject || defaults is not JsonObject defaultObject)
            return false;

        var added = false;

        foreach (var (key, value) in defaultObject)
        {
            if (!savedObject.TryGetPropertyValue(key, out var existing))
            {
                savedObject[key] = value?.DeepClone();
                added = true;
                continue;
            }

            if (FillMissingKeysCore(existing, value))
                added = true;
        }

        return added;
    }

    /// <summary>A detached copy, so the editor cannot half-apply itself to the live config.</summary>
    public static ArenaModeConfig Copy()
    {
        try
        {
            return JsonSerializer.Deserialize<ArenaModeConfig>(
                JsonSerializer.Serialize(ArenaContext.Config), ReadOptions) ?? new ArenaModeConfig();
        }
        catch
        {
            return new ArenaModeConfig();
        }
    }
}
