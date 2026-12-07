using System.Text.Json;
using System.Text.Json.Nodes;
using ArenaMode.Server;
using ArenaMode.Server.Services;
using ArenaMode.Shared;

namespace ArenaMode.Tests;

/// <summary>
/// A saved map list that holds ids which are none of ours (a map pack such as BEAQO appends its
/// own) still gets the upgrade of an otherwise unedited earlier default, and keeps those ids.
/// Own maps are the literal ids of ArenaMapCatalog.DefaultClientAllowlist; the comparison with the
/// historical defaults is unchanged. docs/reports/2026-11/BEAQO-11-REVIEW-20261130.md, finding 1.
/// </summary>
[Collection(ArenaContextSerialCollection.Name)]
public sealed class ForeignMapListTests
{
    // Each historical default and the first revision at which it is NOT upgraded any more
    // (the revision at which a removal of the map that came next is recognised).
    public static readonly (string List, int FirstRefused)[] History =
    {
        (ArenaMapCatalog.YardDefaultClientAllowlist, 8),
        (ArenaMapCatalog.AutoServiceDefaultClientAllowlist, 7),
        (ArenaMapCatalog.IcebergDefaultClientAllowlist, 6),
        (ArenaMapCatalog.BowlDefaultClientAllowlist, 5),
        (ArenaMapCatalog.AirPitDefaultClientAllowlist, 4),
        (ArenaMapCatalog.Bay5DefaultClientAllowlist, 3),
        (ArenaMapCatalog.EquatorDefaultClientAllowlist, 2),
        (ArenaMapCatalog.NativeDefaultClientAllowlist, 1),
        (ArenaMapCatalog.PreviousDefaultClientAllowlist, 1),
        (ArenaMapCatalog.LegacyDefaultClientAllowlist, 1),
    };

    // Foreign token sets, as the player's config would hold them: lower case ids, an id in another
    // case, an id with blanks around it, duplicates.
    public static readonly string[][] Foreign =
    {
        new[] { "beaqo_shipment" },
        new[] { "beaqo_shipment", "beaqo_rust", "beaqo_pool_party" },
        new[] { "BEAQO_Shipment" },
        new[] { " beaqo_shipment " },
        new[] { "beaqo_shipment", "beaqo_shipment" },
        new[] { "beaqo_shipment ", " BEAQO_SHIPMENT" },
    };

    public static IEnumerable<object[]> PlacementData()
    {
        for (int i = 0; i < Foreign.Length; i++)
            foreach (string placement in new[] { "first", "middle", "last" })
                yield return new object[] { i, placement };
    }

    private static string Place(string own, string[] foreign, string placement)
    {
        var tokens = own.Split(',').ToList();
        int at = placement == "first" ? 0 : placement == "middle" ? tokens.Count / 2 : tokens.Count;
        // The foreign tokens keep their own order whatever the place.
        tokens.InsertRange(at, foreign);
        return string.Join(",", tokens);
    }

    private static bool Recorded(int revision) => revision > 0;

    [Theory]
    [MemberData(nameof(PlacementData))]
    public void EveryHistoricalDefaultWithForeignIdsUpgradesAtItsValidRevisionAndKeepsThemInOrder(int foreignSet, string placement)
    {
        var foreign = Foreign[foreignSet];
        foreach (var (list, firstRefused) in History)
            for (int revision = 0; revision < firstRefused; revision++)
            {
                // The three pre-Equator lists are upgraded at revision 0 only, and not once the
                // migration was recorded (an intentional removal of Equator would look like them).
                bool legacy = list.Length < ArenaMapCatalog.EquatorDefaultClientAllowlist.Length;
                bool recorded = Recorded(revision);
                string saved = Place(list, foreign, placement);
                string expected = ArenaMapCatalog.DefaultClientAllowlist + "," + string.Join(",", foreign);
                Assert.Equal(legacy && recorded ? saved : expected,
                    ArenaMapCatalog.UpgradeOptionalClientAllowlist(saved, revision, recorded));
            }
    }

    [Fact]
    public void ForeignIdsKeepTheirOriginalSpellingAndOrderAfterTheNewDefault()
    {
        Assert.Equal(ArenaMapCatalog.DefaultClientAllowlist + ",BEAQO_Rust, beaqo_shipment ,beaqo_rust",
            ArenaMapCatalog.UpgradeOptionalClientAllowlist(
                "BEAQO_Rust," + ArenaMapCatalog.YardDefaultClientAllowlist + ", beaqo_shipment ,beaqo_rust", 7, true));
    }

    [Theory]
    [MemberData(nameof(PlacementData))]
    public void ForeignIdsDoNotRevertTheCutoffs(int foreignSet, string placement)
    {
        var foreign = Foreign[foreignSet];
        foreach (var (list, firstRefused) in History)
            foreach (int revision in new[] { firstRefused, firstRefused + 1, 8, 9, 99 }.Distinct().Where(r => r >= firstRefused))
            {
                string saved = Place(list, foreign, placement);
                Assert.Equal(saved, ArenaMapCatalog.UpgradeOptionalClientAllowlist(saved, revision, true));
            }
    }

    [Theory]
    [MemberData(nameof(PlacementData))]
    public void AnOwnMapTheUserRemovedStaysRemovedWithForeignIdsPresent(int foreignSet, string placement)
    {
        var foreign = Foreign[foreignSet];
        var current = ArenaMapCatalog.DefaultClientAllowlist.Split(',');
        for (int removed = 0; removed < current.Length; removed++)
        {
            string own = string.Join(",", current.Where((_, i) => i != removed));
            string saved = Place(own, foreign, placement);
            for (int revision = 0; revision <= 7; revision++)
                Assert.Equal(saved, ArenaMapCatalog.UpgradeOptionalClientAllowlist(saved, revision, Recorded(revision)));
        }
        // The last own map of a historical default removed as well (Block gone from the Block default).
        string withoutBlock = Place(ArenaMapCatalog.AutoServiceDefaultClientAllowlist, foreign, placement);
        Assert.Equal(withoutBlock, ArenaMapCatalog.UpgradeOptionalClientAllowlist(withoutBlock, 7, true));
    }

    [Fact]
    public void OnlyForeignIdsAndBlankTokensAreLeftAlone()
    {
        foreach (string saved in new[]
                 {
                     "beaqo_shipment", "beaqo_shipment,beaqo_rust", "", " ", ",", "beaqo_shipment,",
                     // Blank tokens stay in the own part, which then differs from every default exactly as
                     // the same list without a foreign id does today.
                     ArenaMapCatalog.YardDefaultClientAllowlist + ",,beaqo_shipment",
                     ArenaMapCatalog.YardDefaultClientAllowlist + ",beaqo_shipment,",
                     "," + ArenaMapCatalog.YardDefaultClientAllowlist + ",beaqo_shipment",
                 })
            for (int revision = 0; revision <= 8; revision++)
                Assert.Equal(saved, ArenaMapCatalog.UpgradeOptionalClientAllowlist(saved, revision, Recorded(revision)));
        Assert.Null(ArenaMapCatalog.UpgradeOptionalClientAllowlist(null!, 0, false));
    }

    [Fact]
    public void AnOwnIdInAnotherCaseIsStillOwnAndKeepsTodaysOrdinalComparison()
    {
        string saved = ArenaMapCatalog.YardDefaultClientAllowlist.Replace("arena_yard", "Arena_Yard") + ",beaqo_shipment";
        Assert.Equal(saved, ArenaMapCatalog.UpgradeOptionalClientAllowlist(saved, 7, true));
    }

    [Theory]
    [MemberData(nameof(PlacementData))]
    public void RevisionEightAndFutureRevisionsAreUntouchedAndTheUpgradeIsIdempotent(int foreignSet, string placement)
    {
        var foreign = Foreign[foreignSet];
        string complete = Place(ArenaMapCatalog.DefaultClientAllowlist, foreign, placement);
        foreach (int revision in new[] { 8, 9, 99 })
            Assert.Equal(complete, ArenaMapCatalog.UpgradeOptionalClientAllowlist(complete, revision, true));
        foreach (var (list, firstRefused) in History)
        {
            string once = ArenaMapCatalog.UpgradeOptionalClientAllowlist(Place(list, foreign, placement), 0, false);
            foreach (int revision in new[] { 0, firstRefused - 1, 7 })
                Assert.Equal(once, ArenaMapCatalog.UpgradeOptionalClientAllowlist(once, revision, Recorded(revision)));
        }
    }

    [Fact]
    public void WithoutForeignIdsTheResultIsTheOldOne()
    {
        foreach (var (list, firstRefused) in History)
            for (int revision = 0; revision <= 9; revision++)
            {
                bool legacy = list.Length < ArenaMapCatalog.EquatorDefaultClientAllowlist.Length;
                bool upgrades = revision < firstRefused && !(legacy && Recorded(revision));
                Assert.Equal(upgrades ? ArenaMapCatalog.DefaultClientAllowlist : list,
                    ArenaMapCatalog.UpgradeOptionalClientAllowlist(list, revision, Recorded(revision)));
            }
    }

    [Fact]
    public void OwnMapsComeFromTheLiteralIdsOnly()
    {
        foreach (string id in ArenaMapCatalog.DefaultClientAllowlist.Split(','))
        {
            Assert.True(ArenaMapCatalog.IsOwnMap(id));
            Assert.True(ArenaMapCatalog.IsOwnMap(id.ToUpperInvariant()));
            Assert.False(ArenaMapCatalog.IsExternalMap(id));
        }
        foreach (string id in new[] { "", " ", "beaqo_shipment", "arena_yard_extra", " arena_yard", "sandbox", "shoreline" })
            Assert.False(ArenaMapCatalog.IsOwnMap(id));
        Assert.False(ArenaMapCatalog.IsOwnMap(null!));
        // Without a mod that patches CanonicalOptionalMapId nothing is external.
        Assert.False(ArenaMapCatalog.IsExternalMap("beaqo_shipment"));
    }

    // ---- server mirror: ConfigStore.FillMissingKeys

    private static JsonObject Saved(string ids, int revision, params string[] foreignKeys)
    {
        var maps = new JsonObject();
        foreach (var id in ids.Split(',', StringSplitOptions.RemoveEmptyEntries))
            maps[id] = new JsonObject { ["enabled"] = false, ["botMax"] = 3, ["spawnZones"] = "user-zone" };
        foreach (var key in foreignKeys)
            maps[key] = new JsonObject { ["enabled"] = true, ["botMax"] = 10, ["spawnZones"] = "foreign-zone" };
        return new JsonObject { ["maps"] = maps, ["optionalMapsRevision"] = revision };
    }

    private static readonly string[][] ForeignKeys =
    {
        new[] { "beaqo_shipment" },
        new[] { "beaqo_shipment", "beaqo_rust", "BEAQO_Pool_Party" },
    };

    public static IEnumerable<object[]> KeyData()
    {
        for (int i = 0; i < ForeignKeys.Length; i++) yield return new object[] { i };
    }

    private static void AssertForeignKept(JsonObject saved, string[] keys)
    {
        var maps = saved["maps"]!.AsObject();
        foreach (var key in keys)
        {
            Assert.True(maps.ContainsKey(key));
            Assert.True(maps[key]!["enabled"]!.GetValue<bool>());
            Assert.Equal(10, maps[key]!["botMax"]!.GetValue<int>());
            Assert.Equal("foreign-zone", maps[key]!["spawnZones"]!.GetValue<string>());
        }
    }

    [Theory]
    [MemberData(nameof(KeyData))]
    public void ServerUpgradesEveryHistoricalDefaultPlusForeignKeysAndKeepsThem(int set)
    {
        var keys = ForeignKeys[set];
        foreach (var (list, firstRefused) in History)
            for (int revision = 0; revision < firstRefused; revision++)
            {
                bool legacy = list.Length < ArenaMapCatalog.EquatorDefaultClientAllowlist.Length;
                if (legacy && revision > 0) continue; // the pre-Equator lists are a revision 0 matter
                var saved = Saved(list, revision, keys);
                var defaults = JsonSerializer.SerializeToNode(new ArenaModeConfig());
                Assert.True(ConfigStore.FillMissingKeys(saved, defaults));
                var maps = saved["maps"]!.AsObject();
                foreach (string own in ArenaMapCatalog.DefaultClientAllowlist.Split(','))
                    Assert.True(maps.ContainsKey(own), $"{own} missing after the upgrade of a revision {revision} default");
                AssertForeignKept(saved, keys);
                Assert.Equal(ArenaMapCatalog.OptionalMapsRevision, saved["optionalMapsRevision"]!.GetValue<int>());
                // Idempotent: a second pass changes nothing and removing an own map afterwards survives.
                Assert.False(ConfigStore.FillMissingKeys(saved, defaults));
                maps.Remove(ArenaMapCatalog.PrisonId);
                Assert.False(ConfigStore.FillMissingKeys(saved, defaults));
                Assert.False(maps.ContainsKey(ArenaMapCatalog.PrisonId));
                AssertForeignKept(saved, keys);
            }
    }

    [Theory]
    [MemberData(nameof(KeyData))]
    public void ServerDoesNotGainAtTheCutoffRevisionAndKeepsRemovals(int set)
    {
        var keys = ForeignKeys[set];
        foreach (var (list, firstRefused) in History)
            foreach (int revision in new[] { firstRefused, 8 }.Where(r => r >= firstRefused && r >= 1).Distinct())
            {
                var saved = Saved(list, revision, keys);
                ConfigStore.FillMissingKeys(saved, JsonSerializer.SerializeToNode(new ArenaModeConfig()));
                var maps = saved["maps"]!.AsObject();
                foreach (string optional in new[] { ArenaMapCatalog.PrisonId, ArenaMapCatalog.RailwayStationId })
                    Assert.Equal(list.Split(',').Contains(optional), maps.ContainsKey(optional));
                AssertForeignKept(saved, keys);
            }

        // An own map removed from the current default stays removed, foreign keys or not.
        var current = ArenaMapCatalog.DefaultClientAllowlist.Split(',');
        foreach (string removed in current.Skip(5)) // the nine optional maps
        {
            var saved = Saved(string.Join(",", current.Where(x => x != removed)), 7, keys);
            ConfigStore.FillMissingKeys(saved, JsonSerializer.SerializeToNode(new ArenaModeConfig()));
            Assert.False(saved["maps"]!.AsObject().ContainsKey(removed));
            AssertForeignKept(saved, keys);
        }
    }

    [Fact]
    public void ServerKeepsForeignOnlyAndFutureRevisionFiles()
    {
        var onlyForeign = Saved("", 7, "beaqo_shipment");
        ConfigStore.FillMissingKeys(onlyForeign, JsonSerializer.SerializeToNode(new ArenaModeConfig()));
        AssertForeignKept(onlyForeign, new[] { "beaqo_shipment" });
        Assert.False(onlyForeign["maps"]!.AsObject().ContainsKey(ArenaMapCatalog.PrisonId));

        var future = Saved(ArenaMapCatalog.YardDefaultClientAllowlist, 9, "beaqo_shipment");
        ConfigStore.FillMissingKeys(future, JsonSerializer.SerializeToNode(new ArenaModeConfig()));
        Assert.Equal(9, future["optionalMapsRevision"]!.GetValue<int>());
        Assert.False(future["maps"]!.AsObject().ContainsKey(ArenaMapCatalog.PrisonId));
        AssertForeignKept(future, new[] { "beaqo_shipment" });
    }
}
