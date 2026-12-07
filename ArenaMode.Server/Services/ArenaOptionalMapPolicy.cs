using System.Text.Json;
using System.Text.Json.Nodes;
using ArenaMode.Shared;
using SPTarkov.Server.Core.Models.Eft.Common;

namespace ArenaMode.Server.Services;

/// <summary>Optional imported maps are discovered from live server data, never a hard mod dependency.</summary>
internal static class ArenaOptionalMapPolicy
{
    // Bound by PatchManager; resolved on each request after all database loaders
    // have run. A missing/unready provider fails closed only for optional maps.
    internal static Func<string, LocationBase?>? FindLocation { get; set; }

    internal static bool IsAvailable(string? map)
    {
        if (!ArenaMapCatalog.IsOptionalMap(map!)) return true;
        try
        {
            string canonicalId = ArenaMapCatalog.CanonicalOptionalMapId(map!);
            var location = FindLocation?.Invoke(canonicalId);
            return location?.Enabled == true && string.Equals(location.Id, canonicalId, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>
    /// The refusal for an optional map that is not available. Our own optional maps name their
    /// matching ArenaMapPort server location; a map that another mod added to the optional set
    /// gets a neutral text that names no mod (decided from literal ids, never through the patched
    /// lookup).
    /// </summary>
    internal static string UnavailableReason(string? map)
        => ArenaMapCatalog.IsOwnMap(map!)
            ? "This map requires its matching enabled ArenaMapPort server location."
            : "This map requires the server part of the mod that adds it, with the map enabled.";

    internal static string ClientConfigJson(ArenaModeConfig config)
    {
        // Filter a detached transport view; never persist availability or change
        // the config editor, user settings, or the shared database location.
        var view = JsonSerializer.SerializeToNode(config)!;
        if (!IsAvailable(ArenaMapCatalog.EquatorId))
            view["maps"]?.AsObject().Remove(ArenaMapCatalog.EquatorId);
        if (!IsAvailable(ArenaMapCatalog.Bay5Id))
            view["maps"]?.AsObject().Remove(ArenaMapCatalog.Bay5Id);
        if (!IsAvailable(ArenaMapCatalog.AirPitId))
            view["maps"]?.AsObject().Remove(ArenaMapCatalog.AirPitId);
        if (!IsAvailable(ArenaMapCatalog.BowlId))
            view["maps"]?.AsObject().Remove(ArenaMapCatalog.BowlId);
        if (!IsAvailable(ArenaMapCatalog.IcebergId))
            view["maps"]?.AsObject().Remove(ArenaMapCatalog.IcebergId);
        if (!IsAvailable(ArenaMapCatalog.AutoServiceId))
            view["maps"]?.AsObject().Remove(ArenaMapCatalog.AutoServiceId);
        if (!IsAvailable(ArenaMapCatalog.YardId))
            view["maps"]?.AsObject().Remove(ArenaMapCatalog.YardId);
        if (!IsAvailable(ArenaMapCatalog.PrisonId))
            view["maps"]?.AsObject().Remove(ArenaMapCatalog.PrisonId);
        if (!IsAvailable(ArenaMapCatalog.RailwayStationId))
            view["maps"]?.AsObject().Remove(ArenaMapCatalog.RailwayStationId);
        return view.ToJsonString();
    }
}
