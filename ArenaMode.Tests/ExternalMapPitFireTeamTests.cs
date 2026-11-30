using ArenaMode.Server.Services;
using ArenaMode.Shared;

namespace ArenaMode.Tests;

/// <summary>
/// A map that another mod adds to the optional set (BEAQO) has no checked spawn rows, space or squad run
/// for a PitFireTeam squad: Tactical and Zombies with a squad are refused there, solo is not, and our own
/// maps decide exactly as before. The external id is simulated by a Harmony postfix on
/// CanonicalOptionalMapId (ExternalMapPackStandIn), because "external" is decided from our literal ids
/// while the pack makes IsOptionalMap say yes.
/// </summary>
[Collection(ArenaContextSerialCollection.Name)]
public sealed class ExternalMapPitFireTeamTests
{
    private const string External = "beaqo_pft_probe";
    private const string Refusal = "This map has not been checked for a PitFireTeam squad; select Solo or another map.";

    private static readonly string[] OwnMaps = ArenaMapCatalog.DefaultClientAllowlist.Split(',');

    private static (bool Ok, string? Reason) Resolve(string map, string mode, bool pitFireTeam)
    {
        bool ok = ArenaAreaCatalog.TryResolve(ArenaAreaCatalog.FullMapId, map, mode, pitFireTeam, out _, out var reason);
        return (ok, reason);
    }

    [Fact]
    public void SquadTacticalAndZombiesAreRefusedOnAnExternalMapWithTheNeutralText()
    {
        using var pack = new ExternalMapPackStandIn(External);
        foreach (string mode in new[] { "tactical", "TACTICAL", "zombie" })
        {
            var (ok, reason) = Resolve(External, mode, pitFireTeam: true);
            Assert.False(ok);
            Assert.Equal(Refusal, reason);
        }
        // The text names no mod.
        Assert.DoesNotContain("BEAQO", Refusal, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("ArenaMapPort", Refusal, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SoloAndTheOtherModesAreNotAffectedOnAnExternalMap()
    {
        using var pack = new ExternalMapPackStandIn(External);
        foreach (string mode in new[] { "deathmatch", "gungame", "teamdeathmatch", "tactical", "zombie" })
            Assert.True(Resolve(External, mode, pitFireTeam: false).Ok, mode);
        // Without a pack the id is no optional map at all and nothing here applies.
        Assert.False(ArenaMapCatalog.IsExternalMap("not_a_map"));
    }

    [Fact]
    public void DominationOnAnExternalMapIsStillRefusedByItsOwnRule()
    {
        using var pack = new ExternalMapPackStandIn(External);
        var (ok, reason) = Resolve(External, "domination", pitFireTeam: false);
        Assert.False(ok);
        Assert.Equal("Domination is not available for this map or area, or with a PitFireTeam squad.", reason);
    }

    [Fact]
    public void OurOwnMapsDecideExactlyAsWithoutAPack()
    {
        string[] modes = { "deathmatch", "gungame", "teamdeathmatch", "tactical", "zombie", "domination", "unknown" };
        var before = new List<(bool, string?)>();
        foreach (string map in OwnMaps)
            foreach (string mode in modes)
                foreach (bool squad in new[] { false, true })
                    before.Add(Resolve(map, mode, squad));

        using var pack = new ExternalMapPackStandIn(External, "beaqo_other");
        var during = new List<(bool, string?)>();
        foreach (string map in OwnMaps)
            foreach (string mode in modes)
                foreach (bool squad in new[] { false, true })
                    during.Add(Resolve(map, mode, squad));

        Assert.Equal(before, during);
        // The refusals that were there stay, and none of them uses the new text.
        Assert.Contains(during, entry => entry.Item2 != null && entry.Item2.StartsWith("Chop Shop", StringComparison.Ordinal));
        Assert.DoesNotContain(during, entry => entry.Item2 == Refusal);
        // The own nine optional maps are never external, whatever the pack answers.
        foreach (string map in OwnMaps) Assert.False(ArenaMapCatalog.IsExternalMap(map));
    }

    [Fact]
    public void TheMapScreenOffersNoSquadFormatOnAnExternalMapAndKeepsSolo()
    {
        using var pack = new ExternalMapPackStandIn(External);
        // The client menu, arm, ack, start and replay all call ArenaAreaCatalog.TryResolve with the
        // squad flag; the area state is the menu's view of the same decision.
        Assert.False(ArenaAreaCatalog.TryResolve(null, External, "tactical", true, out _, out _));
        Assert.False(ArenaAreaCatalog.TryResolve(ArenaAreaCatalog.FullMapId, External, "zombie", true, out _, out _));
        Assert.True(ArenaAreaCatalog.TryResolve(ArenaAreaCatalog.FullMapId, External, "tactical", false, out _, out _));
    }

    // ---- server wording (router refusal of an unavailable optional map)

    [Fact]
    public void TheRouterRefusalNamesArenaMapPortOnlyForOurOwnOptionalMaps()
    {
        const string own = "This map requires its matching enabled ArenaMapPort server location.";
        foreach (string map in new[] { ArenaMapCatalog.EquatorId, ArenaMapCatalog.YardId, ArenaMapCatalog.RailwayStationId, "ARENA_BOWL" })
            Assert.Equal(own, ArenaOptionalMapPolicy.UnavailableReason(map));

        const string neutral = "This map requires the server part of the mod that adds it, with the map enabled.";
        Assert.Equal(neutral, ArenaOptionalMapPolicy.UnavailableReason(External));
        using var pack = new ExternalMapPackStandIn(External);
        Assert.Equal(neutral, ArenaOptionalMapPolicy.UnavailableReason(External));
        Assert.Equal(own, ArenaOptionalMapPolicy.UnavailableReason(ArenaMapCatalog.AirPitId));
        Assert.DoesNotContain("ArenaMapPort", neutral);
    }
}
