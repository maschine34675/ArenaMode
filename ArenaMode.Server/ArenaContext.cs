using ArenaMode.Server.Services;
using SPTarkov.Common.Models.Logging;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services.Bot;

namespace ArenaMode.Server;

/// <summary>
/// Static bridge so Harmony patch methods (which are static) can reach the
/// DI-managed services. Populated by PatchManager at load; same pattern as
/// Redeploy's static helpers.
/// </summary>
public static class ArenaContext
{
    public static ArenaSessionService? Sessions { get; internal set; }
    public static ProfileSnapshotService? Snapshots { get; internal set; }
    public static ArenaProtectedRaidStartService? ProtectedRaidStart { get; internal set; }
    public static ArenaProtectedRaidEndService? ProtectedRaidEnd { get; internal set; }
    public static OrdinaryRaidLifecycleService? OrdinaryRaids { get; internal set; }
    public static MatchBotDetailsCacheService? MatchBotCache { get; internal set; }
    public static ISptLogger<PatchManager>? Logger { get; internal set; }
    public static ArenaModeConfig Config { get; internal set; } = new();
    public static ArenaWeaponVariants? WeaponVariants { get; internal set; }

    /// <summary>
    /// The item template of an id as the server serves it now, null when there is none. Reads the live table
    /// on every call (mods add templates after this is set). Null until PatchManager ran.
    /// </summary>
    public static Func<SPTarkov.Server.Core.Models.Common.MongoId,
        SPTarkov.Server.Core.Models.Eft.Common.Tables.TemplateItem?>? FindTemplate { get; internal set; }

    /// <summary>
    /// The handbook's rouble price per template, published by KitPricer at load so the
    /// config page's "Reload from disk" can price the catalogue again. Null until it ran.
    /// </summary>
    public static IReadOnlyDictionary<string, double>? HandbookPrices { get; internal set; }

    /// <summary>Authored kit source; raid-owned variants never overwrite this or config/kits.json.</summary>
    public static string KitsJson { get; internal set; } = "[]";

    /// <summary>
    /// Gun Game weapon ladder, same shape as a kit but carrying only a primary
    /// weapon (config/ladder.json). Generated from the game's own weapon presets
    /// by tools/generate-ladder.py and shipped as data, so it stays editable.
    /// </summary>
    public static string LadderJson { get; internal set; } = "[]";
}
