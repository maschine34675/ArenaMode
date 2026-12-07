using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ArenaMode.Shared;

/// <summary>
/// Arena's supported native-map contract. Factory night is a time variant of
/// the Factory-day tile: EFT deliberately hides its own tile and swaps the
/// selected location between day/CURR and night/PAST through the time panel.
/// </summary>
public static class ArenaMapCatalog
{
    public const string FactoryDayId = "factory4_day";
    public const string FactoryNightId = "factory4_night";
    public const string LabyrinthId = "labyrinth";
    public const string LaboratoryId = "laboratory";
    public const string CustomsId = "bigmap";
    public const string EquatorId = "arena_equator";
    public const string Bay5Id = "arena_bay5";
    public const string AirPitId = "arena_airpit";
    public const string BowlId = "arena_bowl";
    // Detected by the presence of an enabled live location with this exact ID,
    // never by the ArenaMapPort version: the feature build that ships it and the
    // published 0.4.0 without it carry the same version string.
    public const string IcebergId = "arena_iceberg";
    // Chop Shop is the player-facing name; arena_autoservice is MapPort's fixed
    // location id. Same detection rule as Iceberg: the live location, never the
    // ArenaMapPort version (ArenaMapPort 0.6.0 ships it; the development builds that
    // carried it first were stamped 0.5.0 like the published 0.5.0 without it).
    public const string AutoServiceId = "arena_autoservice";
    // Block is the player-facing name (Arena's own, and ArenaMapPort's "Arena: Block");
    // arena_yard is MapPort's fixed location id. It has nothing to do with the Customs
    // yard area of ArenaAreaCatalog. Same detection rule as Iceberg and Chop Shop: the
    // live location, never the ArenaMapPort version (the development builds that carry
    // the map are stamped 0.6.0 like the published 0.6.0 without it).
    public const string YardId = "arena_yard";
    // Fort is the player-facing name (ArenaMapPort's "Arena: Fort"); arena_prison is
    // MapPort's fixed location id. Same detection rule as Block: the live location, never
    // the ArenaMapPort version (the unreleased feature/v1.0.0 build that carries the map
    // still reports 0.7.0).
    public const string PrisonId = "arena_prison";
    // Skybridge is the player-facing name (ArenaMapPort's "Arena: Skybridge");
    // arena_railwaystation is MapPort's fixed location id. Same detection rule as Fort.
    public const string RailwayStationId = "arena_railwaystation";
    public const string ArenaMapPortPluginId = "com.maschine.ArenaMapPort";
    public const int OptionalMapsRevision = 8;

    public const string LegacyDefaultClientAllowlist =
        FactoryDayId + "," + LabyrinthId + "," + LaboratoryId;

    public const string PreviousDefaultClientAllowlist =
        FactoryDayId + "," + FactoryNightId + "," + LabyrinthId + "," + LaboratoryId;

    public const string NativeDefaultClientAllowlist = PreviousDefaultClientAllowlist + "," + CustomsId;

    public const string EquatorDefaultClientAllowlist = NativeDefaultClientAllowlist + "," + EquatorId;
    public const string Bay5DefaultClientAllowlist = EquatorDefaultClientAllowlist + "," + Bay5Id;
    public const string AirPitDefaultClientAllowlist = Bay5DefaultClientAllowlist + "," + AirPitId;
    public const string BowlDefaultClientAllowlist = AirPitDefaultClientAllowlist + "," + BowlId;
    public const string IcebergDefaultClientAllowlist = BowlDefaultClientAllowlist + "," + IcebergId;
    public const string AutoServiceDefaultClientAllowlist = IcebergDefaultClientAllowlist + "," + AutoServiceId;
    public const string YardDefaultClientAllowlist = AutoServiceDefaultClientAllowlist + "," + YardId;
    public const string DefaultClientAllowlist = YardDefaultClientAllowlist + "," + PrisonId + "," + RailwayStationId;

    // Our own maps are decided from these literal ids and nothing else: the five native ids and the
    // nine ArenaMapPort ids of the current default. Never through CanonicalOptionalMapId,
    // IsOptionalMap or IsSupportedMap: another mod can Harmony-patch CanonicalOptionalMapId so that
    // its own ids answer as optional maps (docs/AREA-RULES.md, "External map packs").
    private static readonly string[] OwnMapIds = DefaultClientAllowlist.Split(',');

    /// <summary>
    /// True for the maps this mod ships support for (the ids of <see cref="DefaultClientAllowlist"/>,
    /// case-insensitive), decided from literal ids only, so a mod that adds map ids at run time cannot
    /// make its ids "own".
    /// </summary>
    public static bool IsOwnMap(string locationId)
    {
        if (locationId == null) return false;
        foreach (var own in OwnMapIds)
            if (string.Equals(locationId, own, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>
    /// An id that answers as an optional map although it is none of ours: a map that another mod added
    /// by patching <see cref="CanonicalOptionalMapId"/>. Without such a mod this is always false.
    /// </summary>
    public static bool IsExternalMap(string locationId)
        => IsOptionalMap(locationId) && !IsOwnMap(locationId);

    public static bool IsSupportedMap(string locationId)
        => string.Equals(locationId, FactoryDayId, StringComparison.OrdinalIgnoreCase)
           || string.Equals(locationId, FactoryNightId, StringComparison.OrdinalIgnoreCase)
           || string.Equals(locationId, LabyrinthId, StringComparison.OrdinalIgnoreCase)
           || string.Equals(locationId, LaboratoryId, StringComparison.OrdinalIgnoreCase)
           || string.Equals(locationId, CustomsId, StringComparison.OrdinalIgnoreCase)
           || IsOptionalMap(locationId);

    public static bool IsEquator(string locationId)
        => string.Equals(locationId, EquatorId, StringComparison.OrdinalIgnoreCase);

    public static bool IsBay5(string locationId)
        => string.Equals(locationId, Bay5Id, StringComparison.OrdinalIgnoreCase);

    public static bool IsAirPit(string locationId)
        => string.Equals(locationId, AirPitId, StringComparison.OrdinalIgnoreCase);

    public static bool IsBowl(string locationId)
        => string.Equals(locationId, BowlId, StringComparison.OrdinalIgnoreCase);

    public static bool IsIceberg(string locationId)
        => string.Equals(locationId, IcebergId, StringComparison.OrdinalIgnoreCase);

    public static bool IsAutoService(string locationId)
        => string.Equals(locationId, AutoServiceId, StringComparison.OrdinalIgnoreCase);

    public static bool IsYard(string locationId)
        => string.Equals(locationId, YardId, StringComparison.OrdinalIgnoreCase);

    public static bool IsPrison(string locationId)
        => string.Equals(locationId, PrisonId, StringComparison.OrdinalIgnoreCase);

    public static bool IsRailwayStation(string locationId)
        => string.Equals(locationId, RailwayStationId, StringComparison.OrdinalIgnoreCase);

    /// <summary>Explicit canonical lookup; unknown names return empty, never another map's ID.</summary>
    // NoInlining: a third-party mod (BEAQO) attaches a Harmony postfix here; an inlined copy in a
    // caller would never see it. ExternalMapPackContractTests pins this attribute.
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string CanonicalOptionalMapId(string locationId)
        => IsEquator(locationId) ? EquatorId : IsBay5(locationId) ? Bay5Id
            : IsAirPit(locationId) ? AirPitId : IsBowl(locationId) ? BowlId
            : IsIceberg(locationId) ? IcebergId
            : IsAutoService(locationId) ? AutoServiceId
            : IsYard(locationId) ? YardId
            : IsPrison(locationId) ? PrisonId
            : IsRailwayStation(locationId) ? RailwayStationId : string.Empty;

    public static bool IsOptionalMap(string locationId) => CanonicalOptionalMapId(locationId).Length != 0;

    public static bool RequiresModeFilteredView(string locationId)
        => string.Equals(locationId, CustomsId, StringComparison.OrdinalIgnoreCase) || IsOptionalMap(locationId);

    public static bool IsFactoryVariant(string locationId)
        => string.Equals(locationId, FactoryDayId, StringComparison.OrdinalIgnoreCase)
           || string.Equals(locationId, FactoryNightId, StringComparison.OrdinalIgnoreCase);

    public static bool IsFactoryNight(string locationId)
        => string.Equals(locationId, FactoryNightId, StringComparison.OrdinalIgnoreCase);

    public static bool AllowlistContains(string allowlist, string locationId)
    {
        if (!IsSupportedMap(locationId) || string.IsNullOrWhiteSpace(allowlist))
            return false;

        foreach (var entry in allowlist.Split(','))
        {
            if (string.Equals(entry.Trim(), locationId, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>
    /// BepInEx preserves an existing value when a Bind default changes. Upgrade
    /// only the exact former default; any edited allowlist remains user-owned.
    /// </summary>
    public static string UpgradeLegacyClientAllowlist(string allowlist)
        => UpgradeOptionalClientAllowlist(allowlist, 0, false);

    /// <summary>
    /// Revision 8 extends the exact Block default with Fort (arena_prison) and Skybridge
    /// (arena_railwaystation) together. Earlier revisions keep their own cutoffs and gain
    /// everything up to the current default: the Chop Shop default only below revision 7,
    /// because at revision 7 a Chop Shop list without Block means Block was removed, and
    /// must acquire none of Block, Fort and Skybridge;
    /// the Iceberg default only below revision 6, because at revision 6 an Iceberg
    /// list without Chop Shop means Chop Shop was removed, and must acquire none of
    /// Chop Shop, Block, Fort and Skybridge; the Bowl default only below revision 5 (Iceberg removed);
    /// the same reasoning holds for the AirPit default below revision 4 (Bowl
    /// removed), the Bay5 default below 3 and the Equator default below 2. A Block
    /// default at revision 8 lacking Fort and Skybridge is an intentional removal and
    /// stays as it is. The old boolean protects an intentional Equator removal that
    /// resembles a pre-Equator default.
    /// </summary>
    public static string UpgradeOptionalClientAllowlist(string allowlist, int revision, bool equatorMigrationRecorded)
    {
        // Ids that are none of ours (a map pack's) are ignored in the comparison and kept: the own
        // part decides exactly as before, and an upgrade appends the foreign tokens to the new
        // default in their original order and spelling. Without a foreign token this is the
        // plain comparison, byte for byte. Deliberate change: an otherwise unedited default plus
        // unknown ids now counts as unedited. Limit: a list that an earlier build already stamped
        // at its revision while foreign ids were present is not rescued (that is the same list as
        // an intentional removal). The Maps entry is user-owned text, so a null stays a null.
        if (allowlist == null)
            return UpgradeOwnClientAllowlist(allowlist, revision, equatorMigrationRecorded);

        var tokens = allowlist.Split(',');
        var own = new List<string>(tokens.Length);
        var foreign = new List<string>();
        foreach (var token in tokens)
        {
            if (IsForeignToken(token)) foreign.Add(token);
            else own.Add(token);
        }
        if (foreign.Count == 0)
            return UpgradeOwnClientAllowlist(allowlist, revision, equatorMigrationRecorded);

        string ownPart = string.Join(",", own);
        string upgraded = UpgradeOwnClientAllowlist(ownPart, revision, equatorMigrationRecorded);
        return string.Equals(upgraded, ownPart, StringComparison.Ordinal)
            ? allowlist
            : upgraded + "," + string.Join(",", foreign);
    }

    private static bool IsForeignToken(string token)
    {
        string trimmed = token.Trim();
        return trimmed.Length != 0 && !IsOwnMap(trimmed);
    }

    private static string UpgradeOwnClientAllowlist(string allowlist, int revision, bool equatorMigrationRecorded)
        => revision < OptionalMapsRevision
           && (string.Equals(allowlist, YardDefaultClientAllowlist, StringComparison.Ordinal)
               || revision < 7 && string.Equals(allowlist, AutoServiceDefaultClientAllowlist, StringComparison.Ordinal)
               || revision < 6 && string.Equals(allowlist, IcebergDefaultClientAllowlist, StringComparison.Ordinal)
               || revision < 5 && string.Equals(allowlist, BowlDefaultClientAllowlist, StringComparison.Ordinal)
               || revision < 4 && string.Equals(allowlist, AirPitDefaultClientAllowlist, StringComparison.Ordinal)
               || revision < 3 && string.Equals(allowlist, Bay5DefaultClientAllowlist, StringComparison.Ordinal)
               || revision < 2 && string.Equals(allowlist, EquatorDefaultClientAllowlist, StringComparison.Ordinal)
               || revision <= 0 && !equatorMigrationRecorded
                   && (string.Equals(allowlist, LegacyDefaultClientAllowlist, StringComparison.Ordinal)
                       || string.Equals(allowlist, PreviousDefaultClientAllowlist, StringComparison.Ordinal)
                       || string.Equals(allowlist, NativeDefaultClientAllowlist, StringComparison.Ordinal)))
            ? DefaultClientAllowlist
            : allowlist;

    public static bool AnyMapAvailable(Func<string, bool> isAvailable)
        => isAvailable != null
           && (isAvailable(FactoryDayId)
               || isAvailable(FactoryNightId)
               || isAvailable(LabyrinthId)
               || isAvailable(LaboratoryId)
               || isAvailable(CustomsId)
               || isAvailable(EquatorId)
               || isAvailable(Bay5Id)
               || isAvailable(AirPitId)
               || isAvailable(BowlId)
               || isAvailable(IcebergId)
               || isAvailable(AutoServiceId)
               || isAvailable(YardId)
               || isAvailable(PrisonId)
               || isAvailable(RailwayStationId));

    /// <summary>
    /// EFT represents both Factory variants with the day tile. Keep the night
    /// database entry out of the generated tile list while making the day tile
    /// visible if either variant is available.
    /// </summary>
    public static bool ShouldDisplayNativeLocation(string locationId, Func<string, bool> isAvailable)
    {
        if (!IsSupportedMap(locationId) || isAvailable == null)
            return false;

        if (IsFactoryNight(locationId))
            return false;

        if (string.Equals(locationId, FactoryDayId, StringComparison.OrdinalIgnoreCase))
            return isAvailable(FactoryDayId) || isAvailable(FactoryNightId);

        return isAvailable(locationId);
    }

    /// <summary>The Factory-day tile remains clickable when only night is enabled.</summary>
    public static bool CanSelectNativeLocation(string locationId, Func<string, bool> isAvailable)
    {
        if (!IsSupportedMap(locationId) || isAvailable == null)
            return false;

        if (string.Equals(locationId, FactoryDayId, StringComparison.OrdinalIgnoreCase))
            return isAvailable(FactoryDayId) || isAvailable(FactoryNightId);

        return isAvailable(locationId);
    }

    /// <summary>
    /// Preserve the requested Factory time when it is enabled; otherwise choose
    /// the only enabled variant. False is the harmless result when neither exists.
    /// </summary>
    public static bool ShouldSelectFactoryNight(
        bool requestedNight,
        bool dayAvailable,
        bool nightAvailable)
    {
        if (requestedNight && nightAvailable)
            return true;

        if (!requestedNight && dayAvailable)
            return false;

        return nightAvailable;
    }

    public static bool HasFactoryTimeChoice(bool dayAvailable, bool nightAvailable)
        => dayAvailable && nightAvailable;
}
