using System.Text.Json;
using System.Text.Json.Nodes;
using ArenaMode.Server;
using ArenaMode.Server.Services;
using ArenaMode.Shared;

namespace ArenaMode.Tests;

/// <summary>
/// Skybridge (arena_railwaystation, ArenaMapPort's id; Arena's player-facing name is Skybridge) as an optional
/// ArenaMapPort map: optional-map revision 8 (together with Fort), no mode refusal solo or
/// with a PitFireTeam squad, the default of eight participants and the live-location discovery.
/// Every rule here is the lead's decision of 2026-11-29 and not yet confirmed by the owner. The
/// team boxes live in SkybridgeTeamSpawnTests. The client adapters (presentation label, lighting,
/// pickup layout, PitFireTeam chains, Domination layout) are Unity code outside this project;
/// their acceptance is pinned by the harnesses.
/// </summary>
[Collection(ArenaContextSerialCollection.Name)]
public sealed class SkybridgeMapTests
{
    private static JsonObject Saved(string ids, int revision)
    {
        var maps = new JsonObject();
        foreach (var id in ids.Split(',', StringSplitOptions.RemoveEmptyEntries))
            maps[id] = new JsonObject { ["enabled"] = false, ["botMax"] = 3, ["spawnZones"] = "user-zone" };
        return new JsonObject { ["maps"] = maps, ["optionalMapsRevision"] = revision };
    }

    private static readonly string FortAndSkybridge
        = "," + ArenaMapCatalog.PrisonId + "," + ArenaMapCatalog.RailwayStationId;

    // Revision 8 extends the exact Block default with Skybridge and Fort together (one revision
    // for both), and Skybridge never arrives without Fort. The exact Chop Shop default gains
    // Block, Skybridge and Fort below revision 7 and is a Block removal at 7; an Iceberg default
    // at revision 6 is a Chop Shop removal; every older exact default keeps its own cutoff and
    // gains the complete current default. Lists that are not an exact default are the user's.
    [Theory]
    [InlineData(ArenaMapCatalog.YardDefaultClientAllowlist, 7, true)]
    [InlineData(ArenaMapCatalog.YardDefaultClientAllowlist, 6, true)]
    [InlineData(ArenaMapCatalog.YardDefaultClientAllowlist, 0, true)]
    [InlineData(ArenaMapCatalog.YardDefaultClientAllowlist, 8, false)]          // both removed at revision 8
    [InlineData(ArenaMapCatalog.YardDefaultClientAllowlist, 9, false)]          // future marker (8 is current)
    [InlineData(ArenaMapCatalog.YardDefaultClientAllowlist, 99, false)]
    [InlineData(ArenaMapCatalog.AutoServiceDefaultClientAllowlist, 6, true)]    // gains Block, Skybridge and Fort
    [InlineData(ArenaMapCatalog.AutoServiceDefaultClientAllowlist, 0, true)]
    [InlineData(ArenaMapCatalog.AutoServiceDefaultClientAllowlist, 7, false)]   // Block removed at revision 7
    [InlineData(ArenaMapCatalog.AutoServiceDefaultClientAllowlist, 8, false)]
    [InlineData(ArenaMapCatalog.AutoServiceDefaultClientAllowlist, 9, false)]
    [InlineData(ArenaMapCatalog.IcebergDefaultClientAllowlist, 5, true)]
    [InlineData(ArenaMapCatalog.IcebergDefaultClientAllowlist, 4, true)]
    [InlineData(ArenaMapCatalog.IcebergDefaultClientAllowlist, 6, false)]       // Chop Shop removed at revision 6
    [InlineData(ArenaMapCatalog.IcebergDefaultClientAllowlist, 7, false)]
    [InlineData(ArenaMapCatalog.IcebergDefaultClientAllowlist, 8, false)]
    [InlineData(ArenaMapCatalog.BowlDefaultClientAllowlist, 4, true)]
    [InlineData(ArenaMapCatalog.BowlDefaultClientAllowlist, 5, false)]          // Iceberg removed at revision 5
    [InlineData(ArenaMapCatalog.AirPitDefaultClientAllowlist, 3, true)]
    [InlineData(ArenaMapCatalog.AirPitDefaultClientAllowlist, 4, false)]
    [InlineData(ArenaMapCatalog.Bay5DefaultClientAllowlist, 2, true)]
    [InlineData(ArenaMapCatalog.Bay5DefaultClientAllowlist, 3, false)]
    [InlineData(ArenaMapCatalog.EquatorDefaultClientAllowlist, 1, true)]
    [InlineData(ArenaMapCatalog.EquatorDefaultClientAllowlist, 2, false)]
    [InlineData(ArenaMapCatalog.NativeDefaultClientAllowlist, 0, true)]
    [InlineData(ArenaMapCatalog.PreviousDefaultClientAllowlist, 0, true)]
    [InlineData(ArenaMapCatalog.LegacyDefaultClientAllowlist, 0, true)]
    [InlineData(ArenaMapCatalog.DefaultClientAllowlist, 7, false)]              // already complete
    [InlineData(ArenaMapCatalog.DefaultClientAllowlist, 8, false)]
    [InlineData(ArenaMapCatalog.DefaultClientAllowlist, 9, false)]
    [InlineData("factory4_day,arena_autoservice", 6, false)]                    // custom lists
    [InlineData("factory4_day,custom-map", 0, false)]
    [InlineData(ArenaMapCatalog.YardDefaultClientAllowlist + ",arena_railwaystation", 7, false)]
    [InlineData(ArenaMapCatalog.YardDefaultClientAllowlist + ",arena_prison", 7, false)]
    // The exact Block default plus an unknown id at revision 7 used to be "edited"; it now counts as unedited and keeps the id
    // (the one deliberate change of the external-map work; ForeignMapListTests owns the cases).
    [InlineData(ArenaMapCatalog.AutoServiceDefaultClientAllowlist + ",arena_railwaystation", 6, false)]
    [InlineData("factory4_day,arena_railwaystation,arena_prison", 7, false)]
    public void MigrationOnlyExtendsRecognizedHistoricalDefaults(string ids, int revision, bool gain)
    {
        Assert.Equal(gain ? ArenaMapCatalog.DefaultClientAllowlist : ids,
            ArenaMapCatalog.UpgradeOptionalClientAllowlist(ids, revision, revision > 0));
        var saved = Saved(ids, revision);
        var maps = saved["maps"]!.AsObject();
        var defaults = JsonSerializer.SerializeToNode(new ArenaModeConfig())!;
        var defaultsBefore = defaults.ToJsonString();
        var had = ids.Split(',');
        bool hadSkybridge = had.Contains(ArenaMapCatalog.RailwayStationId);
        bool hadFort = had.Contains(ArenaMapCatalog.PrisonId);
        bool hadBlock = had.Contains(ArenaMapCatalog.YardId);
        bool hadChopShop = had.Contains(ArenaMapCatalog.AutoServiceId);
        for (int pass = 0; pass < 2; pass++)
        {
            ConfigStore.FillMissingKeys(saved, defaults);
            Assert.Equal(gain || hadSkybridge, maps.ContainsKey(ArenaMapCatalog.RailwayStationId));
            Assert.Equal(gain || hadFort, maps.ContainsKey(ArenaMapCatalog.PrisonId));
            Assert.Equal(gain || hadBlock, maps.ContainsKey(ArenaMapCatalog.YardId));
            // A gain brings the complete current default; a refusal adds no optional map.
            Assert.Equal(gain || hadChopShop, maps.ContainsKey(ArenaMapCatalog.AutoServiceId));
            foreach (var id in had)
            {
                Assert.False(maps[id]!["enabled"]!.GetValue<bool>());
                Assert.Equal(3, maps[id]!["botMax"]!.GetValue<int>());
                Assert.Equal("user-zone", maps[id]!["spawnZones"]!.GetValue<string>());
            }
            Assert.Equal(Math.Max(ArenaMapCatalog.OptionalMapsRevision, revision),
                saved["optionalMapsRevision"]!.GetValue<int>());
            Assert.Equal(defaultsBefore, defaults.ToJsonString());
        }
        if (!gain) return;
        var skybridge = saved.Deserialize<ArenaModeConfig>()!.Maps[ArenaMapCatalog.RailwayStationId];
        Assert.True(skybridge.Enabled);
        Assert.Equal("BotZone_Main", skybridge.SpawnZones);
        Assert.Equal(8, skybridge.BotMax);
        Assert.Equal(8, skybridge.MaxBotPerZone);
        Assert.Equal(4, skybridge.BurstMinAliveBots);
        // Once upgraded, deleting Skybridge must survive the next repair, and so must deleting
        // Fort, even though the remaining map set again looks like an exact default.
        maps.Remove(ArenaMapCatalog.RailwayStationId);
        Assert.False(ConfigStore.FillMissingKeys(saved, defaults));
        Assert.False(maps.ContainsKey(ArenaMapCatalog.RailwayStationId));
        Assert.True(maps.ContainsKey(ArenaMapCatalog.PrisonId));
        maps.Remove(ArenaMapCatalog.PrisonId);
        Assert.False(ConfigStore.FillMissingKeys(saved, defaults));
        Assert.False(maps.ContainsKey(ArenaMapCatalog.PrisonId));
        Assert.Equal(ArenaMapCatalog.YardDefaultClientAllowlist, ArenaMapCatalog.UpgradeOptionalClientAllowlist(
            ArenaMapCatalog.YardDefaultClientAllowlist, ArenaMapCatalog.OptionalMapsRevision, true));
    }

    [Fact]
    public void ExistingDisabledSkybridgeAndMalformedRevisionStayUserOwned()
    {
        var saved = JsonNode.Parse("""
            {"optionalMapsRevision":"invalid","maps":{
              "arena_railwaystation":{"enabled":false,"botMax":3,"spawnZones":"my-zone"}}}
            """)!;
        for (int pass = 0; pass < 2; pass++)
        {
            ConfigStore.FillMissingKeys(saved, JsonSerializer.SerializeToNode(new ArenaModeConfig()));
            var entry = saved["maps"]![ArenaMapCatalog.RailwayStationId]!;
            Assert.False(entry["enabled"]!.GetValue<bool>());
            Assert.Equal(3, entry["botMax"]!.GetValue<int>());
            Assert.Equal("my-zone", entry["spawnZones"]!.GetValue<string>());
            Assert.Equal("invalid", saved["optionalMapsRevision"]!.GetValue<string>());
            Assert.Null(saved["maps"]![ArenaMapCatalog.PrisonId]);
            Assert.Null(saved["maps"]![ArenaMapCatalog.YardId]);
            Assert.Null(saved["maps"]![ArenaMapCatalog.AutoServiceId]);
        }
        // A malformed marker over an exact former default never re-enables a map: the server
        // reads it as int.MaxValue, so neither the Block nor the Chop Shop default gains any map.
        foreach (string exact in new[] { ArenaMapCatalog.YardDefaultClientAllowlist, ArenaMapCatalog.AutoServiceDefaultClientAllowlist })
        {
            var former = Saved(exact, 0);
            former["optionalMapsRevision"] = "invalid";
            ConfigStore.FillMissingKeys(former, JsonSerializer.SerializeToNode(new ArenaModeConfig()));
            Assert.Null(former["maps"]![ArenaMapCatalog.RailwayStationId]);
            Assert.Null(former["maps"]![ArenaMapCatalog.PrisonId]);
            Assert.Equal("invalid", former["optionalMapsRevision"]!.GetValue<string>());
        }
    }

    [Fact]
    public void RealReloadPersistsSkybridgeAndHonorsItsRemovalOnNextReload()
    {
        string previousDir = ConfigStore.ConfigDir;
        var previousConfig = ArenaContext.Config;
        string directory = Path.Combine(Path.GetTempPath(), "arena-skybridge-config-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            ConfigStore.Initialize(directory);
            File.WriteAllText(ConfigStore.ConfigFile, Saved(ArenaMapCatalog.YardDefaultClientAllowlist, 7).ToJsonString());
            Assert.Equal(ConfigResult.Success, ConfigStore.Reload(out _));
            Assert.True(ArenaContext.Config.IsMapEnabled(ArenaMapCatalog.RailwayStationId));
            Assert.True(ArenaContext.Config.IsMapEnabled(ArenaMapCatalog.PrisonId));
            // The existing Block entry keeps the user's disabled state.
            Assert.False(ArenaContext.Config.IsMapEnabled(ArenaMapCatalog.YardId));
            var saved = JsonNode.Parse(File.ReadAllText(ConfigStore.ConfigFile))!;
            Assert.Equal(ArenaMapCatalog.OptionalMapsRevision, saved["optionalMapsRevision"]!.GetValue<int>());
            Assert.Equal(8, saved["optionalMapsRevision"]!.GetValue<int>());
            saved["maps"]!.AsObject().Remove(ArenaMapCatalog.RailwayStationId);
            File.WriteAllText(ConfigStore.ConfigFile, saved.ToJsonString());
            Assert.Equal(ConfigResult.Success, ConfigStore.Reload(out _));
            Assert.False(ArenaContext.Config.Maps.ContainsKey(ArenaMapCatalog.RailwayStationId));
            Assert.True(ArenaContext.Config.Maps.ContainsKey(ArenaMapCatalog.PrisonId));
            // The removal is also persisted: the file still lacks Skybridge afterwards.
            var after = JsonNode.Parse(File.ReadAllText(ConfigStore.ConfigFile))!;
            Assert.Null(after["maps"]![ArenaMapCatalog.RailwayStationId]);
            Assert.NotNull(after["maps"]![ArenaMapCatalog.PrisonId]);

            // A Chop Shop default at revision 7 is a Block removal: a reload gains none of the three,
            // and stamps the new revision without touching the map set.
            File.WriteAllText(ConfigStore.ConfigFile, Saved(ArenaMapCatalog.AutoServiceDefaultClientAllowlist, 7).ToJsonString());
            Assert.Equal(ConfigResult.Success, ConfigStore.Reload(out _));
            Assert.False(ArenaContext.Config.Maps.ContainsKey(ArenaMapCatalog.YardId));
            Assert.False(ArenaContext.Config.Maps.ContainsKey(ArenaMapCatalog.RailwayStationId));
            Assert.False(ArenaContext.Config.Maps.ContainsKey(ArenaMapCatalog.PrisonId));
            var kept = JsonNode.Parse(File.ReadAllText(ConfigStore.ConfigFile))!;
            Assert.Equal(8, kept["optionalMapsRevision"]!.GetValue<int>());
            Assert.Null(kept["maps"]![ArenaMapCatalog.RailwayStationId]);

            // A Chop Shop default below revision 7 gains all three at once.
            File.WriteAllText(ConfigStore.ConfigFile, Saved(ArenaMapCatalog.AutoServiceDefaultClientAllowlist, 6).ToJsonString());
            Assert.Equal(ConfigResult.Success, ConfigStore.Reload(out _));
            Assert.True(ArenaContext.Config.IsMapEnabled(ArenaMapCatalog.YardId));
            Assert.True(ArenaContext.Config.IsMapEnabled(ArenaMapCatalog.RailwayStationId));
            Assert.True(ArenaContext.Config.IsMapEnabled(ArenaMapCatalog.PrisonId));
        }
        finally
        {
            ConfigStore.Initialize(previousDir);
            ArenaContext.Config = previousConfig;
            File.Delete(Path.Combine(directory, "config.json"));
            Directory.Delete(directory);
        }
    }

    [Theory]
    [InlineData("arena_railwaystation")]
    [InlineData("ARENA_RAILWAYSTATION")]
    [InlineData("Arena_RailwayStation")]
    public void SkybridgeIsOptionalAndAdmitsEveryModeSoloAndWithAPitFireTeamSquad(string map)
    {
        Assert.Equal(ArenaMapCatalog.RailwayStationId, ArenaMapCatalog.CanonicalOptionalMapId(map));
        Assert.True(ArenaMapCatalog.IsRailwayStation(map));
        Assert.False(ArenaMapCatalog.IsPrison(map));
        Assert.False(ArenaMapCatalog.IsYard(map));
        Assert.True(ArenaMapCatalog.IsSupportedMap(map));
        Assert.True(ArenaMapCatalog.IsOptionalMap(map));
        Assert.True(ArenaMapCatalog.AnyMapAvailable(ArenaMapCatalog.IsRailwayStation));
        Assert.True(ArenaMapCatalog.ShouldDisplayNativeLocation(map, ArenaMapCatalog.IsRailwayStation));
        Assert.True(ArenaMapCatalog.CanSelectNativeLocation(map, ArenaMapCatalog.IsRailwayStation));
        Assert.True(ArenaMapCatalog.RequiresModeFilteredView(map));
        Assert.True(ArenaMapCatalog.AllowlistContains(ArenaMapCatalog.DefaultClientAllowlist, map));
        Assert.False(ArenaMapCatalog.AllowlistContains(ArenaMapCatalog.YardDefaultClientAllowlist, map));
        Assert.False(ArenaMapCatalog.AllowlistContains(ArenaMapCatalog.AutoServiceDefaultClientAllowlist, map));
        // No refusal anywhere (the lead's decision, not confirmed by the owner): Tactical and
        // Zombies are admitted solo and with a PitFireTeam squad, and the shared resolver answers
        // with neither an area nor a reason.
        foreach (string mode in new[] { "deathmatch", "gungame", "teamdeathmatch", "zombie", "tactical" })
        foreach (bool pitFireTeam in mode is "zombie" or "tactical" ? new[] { false, true } : new[] { false })
        {
            Assert.True(ArenaAreaCatalog.TryResolve(ArenaAreaCatalog.FullMapId, map, mode, pitFireTeam,
                out var area, out var reason), $"{mode} pft={pitFireTeam}");
            Assert.Null(area);
            Assert.Null(reason);
        }
        foreach (string unknown in new[] { "arena_railwaystation_extra", "arena_railwaystation2", "railwaystation", "skybridge", "arena_skybridge", " arena_railwaystation", "arena_railwaystation " })
        {
            Assert.False(ArenaMapCatalog.IsRailwayStation(unknown));
            Assert.False(ArenaMapCatalog.IsSupportedMap(unknown));
            Assert.Equal(string.Empty, ArenaMapCatalog.CanonicalOptionalMapId(unknown));
        }
    }

    // Whatever the mode and whichever format, Skybridge resolves exactly as Block does: neither map
    // carries a refusal of its own, so the generic rules decide for both.
    [Theory]
    [InlineData("deathmatch", false)] [InlineData("deathmatch", true)]
    [InlineData("gungame", false)] [InlineData("gungame", true)]
    [InlineData("teamdeathmatch", false)] [InlineData("teamdeathmatch", true)]
    [InlineData("zombie", false)] [InlineData("zombie", true)]
    [InlineData("tactical", false)] [InlineData("tactical", true)]
    [InlineData("domination", false)] [InlineData("domination", true)]
    public void SkybridgeResolvesLikeBlockInEveryModeAndFormat(string mode, bool pitFireTeam)
    {
        foreach (string area in new[] { ArenaAreaCatalog.FullMapId, ArenaAreaCatalog.CustomsYardId, "unknown-area" })
        {
            bool block = ArenaAreaCatalog.TryResolve(area, ArenaMapCatalog.YardId, mode, pitFireTeam, out var blockArea, out var blockReason);
            bool own = ArenaAreaCatalog.TryResolve(area, ArenaMapCatalog.RailwayStationId, mode, pitFireTeam, out var ownArea, out var ownReason);
            Assert.Equal(block, own);
            Assert.Equal(blockReason, ownReason);
            Assert.Equal(blockArea == null, ownArea == null);
        }
    }

    [Theory]
    [InlineData("arena_railwaystation")]
    [InlineData("ARENA_RAILWAYSTATION")]
    public void SkybridgeAdmitsWholeMapDominationWithoutPitFireTeamOrAreas(string map)
    {
        Assert.True(ArenaAreaCatalog.TryResolve(ArenaAreaCatalog.FullMapId, map, "domination", false, out var area, out var reason));
        Assert.Null(area); Assert.Null(reason);
        Assert.True(ArenaAreaCatalog.TryResolve(null, map, "DOMINATION", false, out _, out _));
        // Domination keeps its generic PitFireTeam refusal; Skybridge adds none of its own.
        Assert.False(ArenaAreaCatalog.TryResolve(ArenaAreaCatalog.FullMapId, map, "domination", true, out _, out reason));
        Assert.Equal("Domination is not available for this map or area, or with a PitFireTeam squad.", reason);
        foreach (string bounded in new[] { ArenaAreaCatalog.CustomsYardId, "unknown-area" })
            Assert.False(ArenaAreaCatalog.TryResolve(bounded, map, "domination", false, out _, out _));
        Assert.True(ArenaTeamBoxCatalog.Applies(map, "domination"));
        Assert.Equal(20, ArenaParticipantPolicy.MaximumFor(map, "domination"));
        Assert.True(ArenaParticipantPolicy.TryResolve(map, "domination", false, false, 20, out var count, out _));
        Assert.Equal(20, count);
        foreach (int invalid in new[] { 3, 22, 24 })
            Assert.False(ArenaParticipantPolicy.TryResolve(map, "domination", false, false, invalid, out _, out _));
        Assert.False(ArenaAreaCatalog.TryResolve(ArenaAreaCatalog.FullMapId, "arena_railwaystation_extra", "domination", false, out _, out _));
    }

    // The installed Bot rows of arena_railwaystation (eighteen, seven bots leave eleven spare) put Skybridge in
    // the 8-group with Block, Iceberg and Bowl. Ranges stay generic.
    [Theory]
    [InlineData("arena_railwaystation")]
    [InlineData("ARENA_RAILWAYSTATION")]
    public void SkybridgeDefaultsToEightParticipants(string map)
    {
        foreach (string mode in new[] { "deathmatch", "gungame", "teamdeathmatch" })
        {
            Assert.Equal(8, ArenaParticipantPolicy.DefaultTotal(map, mode));
            Assert.True(ArenaParticipantPolicy.TryResolve(map, mode, false, false, 8, out var count, out _));
            Assert.Equal(8, count);
            Assert.True(ArenaParticipantPolicy.TryResolve(map, mode, false, false, 6, out count, out _));
            Assert.Equal(6, count);
        }
        Assert.Equal(24, ArenaParticipantPolicy.MaximumFor(map, "deathmatch"));
        Assert.Equal(20, ArenaParticipantPolicy.MaximumFor(map, "teamdeathmatch"));
        // The neighbours keep their own defaults.
        Assert.Equal(4, ArenaParticipantPolicy.DefaultTotal(ArenaMapCatalog.EquatorId, "deathmatch"));
        Assert.Equal(6, ArenaParticipantPolicy.DefaultTotal(ArenaMapCatalog.AutoServiceId, "deathmatch"));
        Assert.Equal(8, ArenaParticipantPolicy.DefaultTotal(ArenaMapCatalog.YardId, "deathmatch"));
    }

    [Fact]
    public void ServerDefaultMapSetAndRowEqualTheClientDefault()
    {
        // ConfigStore recognizes historical defaults by exact map set; the
        // current server default must therefore be the current client default.
        var keys = new ArenaModeConfig().Maps.Keys.OrderBy(x => x, StringComparer.Ordinal);
        Assert.Equal(ArenaMapCatalog.DefaultClientAllowlist.Split(',').OrderBy(x => x, StringComparer.Ordinal), keys);
        Assert.Equal(ArenaMapCatalog.DefaultClientAllowlist, ArenaMapCatalog.YardDefaultClientAllowlist + FortAndSkybridge);
        Assert.Equal(8, ArenaMapCatalog.OptionalMapsRevision);
        Assert.Equal(ArenaMapCatalog.OptionalMapsRevision, new ArenaModeConfig().OptionalMapsRevision);
        var map = new ArenaModeConfig().Maps[ArenaMapCatalog.RailwayStationId];
        Assert.True(map.Enabled);
        Assert.Equal("BotZone_Main", map.SpawnZones);
        Assert.Equal(8, map.BotMax);
        Assert.Equal(8, map.MaxBotPerZone);
        Assert.Equal(4, map.BurstMinAliveBots);
    }

    // Detection is the live location by its exact id, asked afresh on every request;
    // no other map's presence and no version string stands in for it.
    [Theory]
    [InlineData("present", true)]
    [InlineData("disabled", false)]
    [InlineData("missing", false)]
    [InlineData("wrong-id", false)]
    [InlineData("other-imported-map", false)]
    [InlineData("throws", false)]
    public void DiscoveryFollowsTheLiveLocationOnly(string scenario, bool advertised)
    {
        var oldLookup = ArenaOptionalMapPolicy.FindLocation;
        try
        {
            var calls = new List<string>();
            ArenaOptionalMapPolicy.FindLocation = id =>
            {
                calls.Add(id);
                return scenario switch
                {
                    "present" => id == ArenaMapCatalog.RailwayStationId
                        ? new SPTarkov.Server.Core.Models.Eft.Common.LocationBase { Id = id, Enabled = true } : null,
                    "disabled" => new() { Id = id, Enabled = false },
                    "wrong-id" => new() { Id = "arena_railwaystation_extra", Enabled = true },
                    "other-imported-map" => new() { Id = ArenaMapCatalog.YardId, Enabled = true },
                    "throws" => throw new InvalidOperationException("lookup failed"),
                    _ => null
                };
            };
            Assert.Equal(advertised, ArenaOptionalMapPolicy.IsAvailable(ArenaMapCatalog.RailwayStationId));
            Assert.Equal(advertised, ArenaOptionalMapPolicy.IsAvailable("ARENA_RAILWAYSTATION"));
            Assert.Equal(ArenaMapCatalog.RailwayStationId, calls[^1]);
            var config = new ArenaModeConfig();
            string before = JsonSerializer.Serialize(config);
            calls.Clear();
            using var view = JsonDocument.Parse(ArenaOptionalMapPolicy.ClientConfigJson(config));
            var viewMaps = view.RootElement.GetProperty("maps");
            Assert.Equal(advertised, viewMaps.TryGetProperty(ArenaMapCatalog.RailwayStationId, out _));
            // Another imported map in the lookup's place never advertises Skybridge or Fort.
            Assert.False(viewMaps.TryGetProperty(ArenaMapCatalog.PrisonId, out _));
            // The lookup is repeated for each map in turn: Skybridge is asked last, after Block and Fort.
            Assert.Equal(ArenaMapCatalog.YardId, calls[^3]);
            Assert.Equal(ArenaMapCatalog.PrisonId, calls[^2]);
            Assert.Equal(ArenaMapCatalog.RailwayStationId, calls[^1]);
            Assert.Equal(before, JsonSerializer.Serialize(config));
        }
        finally { ArenaOptionalMapPolicy.FindLocation = oldLookup; }
    }
}
