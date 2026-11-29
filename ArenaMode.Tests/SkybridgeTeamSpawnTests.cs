using System.Text.Json;
using ArenaMode.Server;
using ArenaMode.Server.Services;
using ArenaMode.Shared;
using SPTarkov.Server.Core.Models.Eft.Common;

namespace ArenaMode.Tests;

public sealed class SkybridgeTeamSpawnTests
{
    // Frozen Skybridge TeamFight evidence (railwaystation.modes.json of ArenaMapPort's unreleased
    // feature/v1.0.0; arena_railwaystation, Arena's name Skybridge). USEC = the ten "Usec house"
    // markers of the east pocket (SPAWNS/SPAWN_BOUND_FIGHTER, yaw 90, y -0.5627), BEAR = the ten
    // "Bear house" markers of the west pocket (SPAWNS/SPAWN_BOUND_FIGHTER (1), yaw 0, y 0.5273 ..
    // 0.5423), each in ascending marker order (5..14); marker (n) is point n - 4. X/Y/Z and yaw
    // are the markers' own: no height is substituted. Every number is MapPort's, not yet measured
    // natively in Arena, and the lead's decision of 2026-11-29, not confirmed by the owner.
    private static readonly (float X, float Y, float Z, float Yaw)[] OriginalPoints =
    [
        (79.1718f, -0.5627f, -9.7799f, 270.319f),
        (79.5708f, -0.5627f, -5.5379f, 268.244f),
        (78.2598f, -0.5627f, -2.3189f, 219.8881f),
        (75.4398f, -0.5627f, -9.826f, 268.2441f),
        (75.0898f, -0.5627f, -5.5409f, 283.2444f),
        (72.9148f, -0.5627f, -2.854f, 266.3286f),
        (74.0848f, -0.5627f, -11.494f, 310.8971f),
        (75.8118f, -0.5627f, -1.8479f, 176.152f),
        (76.8848f, -0.5627f, -7.614f, 269.603f),
        (73.5748f, -0.5627f, -7.974f, 275.1978f),
        (-57.4092f, 0.5373f, 0.174f, 90f),
        (-56.9552f, 0.5423f, -3.694f, 99.3006f),
        (-58.7332f, 0.5343f, -7.279f, 89.9995f),
        (-57.8312f, 0.5343f, -10.549f, 67.1205f),
        (-62.3792f, 0.5363f, -2.958f, 118.2587f),
        (-61.3812f, 0.5343f, -7.743f, 73.2586f),
        (-63.7982f, 0.5343f, -9.419f, 76.1123f),
        (-64.0802f, 0.5373f, 0.13f, 122.7909f),
        (-60.6952f, 0.5273f, 1.456f, 104.6875f),
        (-55.2552f, 0.5273f, -7.934f, 89.6875f),
    ];

    private const string InstalledRoot = @"D:\SPT41\SPT_Runtime\user\mods\ArenaMapPort\db\arena_railwaystation";

    // The installed arena_railwaystation-bot-core-04 row of ArenaMapPort (the donor of
    // Skybridge). The test InstalledDonorAndOutsideDestinationMatchTheInstalledMapPortRow pins it
    // against the installed base.json itself.
    internal static SpawnPointParam Donor() => JsonSerializer.Deserialize<SpawnPointParam>("""
        {"Id":"arena_railwaystation-bot-core-04","Position":{"x":-0.9,"y":1.43,"z":30.44},"Rotation":0,
        "BotZoneName":"BotZone_Main","CorePointId":0,"DelayToCanSpawnSec":4,
        "Categories":["Bot","BotPmc"],"Sides":["Savage"],"Infiltration":"",
        "ColliderParams":{"_parent":"SpawnSphereParams","_props":{"Center":{"x":0,"y":0,"z":0},"Radius":25}}}
        """)!;

    private static LocationBase Map() => new()
    {
        Id = ArenaMapCatalog.RailwayStationId,
        SpawnPointParams = [Donor(), Donor() with { Id = "unrelated-native-marker" }],
        Waves = [], BossLocationSpawn = [], BotLocationModifier = new(),
    };

    private static JsonElement InstalledBase()
    {
        string path = Path.Combine(InstalledRoot, "base.json");
        if (!File.Exists(path))
            throw new InvalidOperationException(
                $"Installed Skybridge data is missing: {path}. Install an ArenaMapPort build that ships arena_railwaystation.");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.Clone();
    }

    [Fact]
    public void CatalogRetainsAllTwentyOriginalPositionsFactionsAndYaws()
    {
        var formation = ArenaTeamBoxCatalog.RailwayStation;
        Assert.Same(formation, ArenaTeamBoxCatalog.Find("ARENA_RAILWAYSTATION"));
        Assert.Same(formation, ArenaTeamBoxCatalog.Find("Arena_RailwayStation"));
        Assert.Same(formation, ArenaTeamBoxCatalog.Find(ArenaMapCatalog.RailwayStationId));
        Assert.Equal("arena_railwaystation", formation.MapId);
        Assert.Equal("Skybridge", formation.DisplayName);
        Assert.Equal("arena-railwaystation-tdm-v1-", formation.IdPrefix);
        Assert.Equal("ArenaRailwayStation", formation.Infiltration);
        Assert.Equal("USEC east / BEAR west", formation.TeamDescription);
        Assert.Equal("BotZone_Main", formation.Zone);
        Assert.Equal(0, formation.CorePointId);
        Assert.Equal(10, formation.CapacityPerTeam);
        Assert.Equal(20, formation.MaximumParticipants);
        Assert.Equal(20, formation.Points.Count);
        Assert.Equal(20, formation.Points.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count());
        for (int i = 0; i < OriginalPoints.Length; i++)
        {
            bool usec = i < 10;
            string id = $"arena-railwaystation-tdm-v1-{(usec ? "east" : "west")}-{i % 10 + 1:00}";
            var point = formation.Points[i];
            var expected = OriginalPoints[i];
            Assert.Equal(id, point.Id);
            Assert.Equal(usec, point.Usec);
            Assert.Equal(expected.X, point.X); Assert.Equal(expected.Y, point.Y);
            Assert.Equal(expected.Z, point.Z); Assert.Equal(expected.Yaw, point.Yaw);
            Assert.Same(point, formation.Find(id));
            Assert.True(formation.Owns(id));
            Assert.True(formation.InsideBooth(point.X, point.Y, point.Z, usec), id + " inside its own box");
            Assert.False(formation.InsideBooth(point.X, point.Y, point.Z, !usec), id + " outside the other box");
        }
        // The east pocket is one flat floor (-0.5627), the west pocket a floor of 0.5273 .. 0.5423:
        // the whole catalogue lies between -0.5627 and 0.5423.
        Assert.Equal(-0.5627f, formation.Points.Min(p => p.Y));
        Assert.Equal(0.5423f, formation.Points.Max(p => p.Y));
        Assert.All(formation.Points.Where(p => p.Usec), p => Assert.Equal(-0.5627f, p.Y));
        Assert.Equal(0.5273f, formation.Points.Where(p => !p.Usec).Min(p => p.Y));
        Assert.Equal(new[] { "Skybridge East Gate", "Skybridge West Gate" }, formation.BoothExits);
        // Usec house (9) = MapPort player-usec (east-05, index 4); Bear house (7) = MapPort
        // player-bear (west-03, index 12). MapPort's two "All" rows are Usec house (10) and
        // Bear house (9), which are not anchors.
        Assert.Same(formation.Points[4], formation.BoothAnchor(true));
        Assert.Same(formation.Points[12], formation.BoothAnchor(false));
        Assert.Equal("arena-railwaystation-tdm-v1-east-05", formation.BoothAnchor(true).Id);
        Assert.Equal("arena-railwaystation-tdm-v1-west-03", formation.BoothAnchor(false).Id);
        Assert.Equal((75.0898f, -0.5627f, -5.5409f), (formation.BoothAnchor(true).X, formation.BoothAnchor(true).Y, formation.BoothAnchor(true).Z));
        Assert.Equal((-58.7332f, 0.5343f, -7.279f), (formation.BoothAnchor(false).X, formation.BoothAnchor(false).Y, formation.BoothAnchor(false).Z));
        Assert.True(formation.BoothAnchor(true).Usec);
        Assert.False(formation.BoothAnchor(false).Usec);
        Assert.Equal("arena_railwaystation-bot-core-04", formation.Donor.Id);
        Assert.Equal((-0.9f, 1.43f, 30.44f), (formation.Donor.X, formation.Donor.Y, formation.Donor.Z));
        Assert.Equal((-0.9f, 1.43f, 30.44f), (formation.Destination.X, formation.Destination.Y, formation.Destination.Z));
        Assert.Equal(string.Empty, formation.Destination.Id);
        foreach (bool usec in new[] { true, false })
            Assert.False(formation.InsideBooth(formation.Destination.X, formation.Destination.Y, formation.Destination.Z, usec));
        // Every MapPort build that ships Skybridge exposes GatesOpen, so there is no legacy
        // minimum. The four sliding doors are 2.0 s linear drives at drive scale 1.0, so the
        // ordinary ten-second watchdog stays (Block's and Chop Shop's is fifteen).
        Assert.Equal(0f, formation.MinimumGateOpeningSeconds);
        Assert.Equal(10f, formation.GateOpeningTimeoutSeconds);
        Assert.Null(formation.Find("arena-railwaystation-tdm-v1-east-11"));
        Assert.Null(formation.Find("arena-railwaystation-tdm-v1-west-00"));
        Assert.Null(formation.Find("arena-railwaystation-tdm-v1-west-05 "));
        Assert.False(formation.Owns(ArenaEquatorTeamSpawns.Points[0].Id));
        Assert.False(formation.Owns(ArenaTeamBoxCatalog.Iceberg.Points[0].Id));
        Assert.False(formation.Owns(ArenaTeamBoxCatalog.AutoService.Points[0].Id));
        Assert.False(formation.Owns(ArenaTeamBoxCatalog.Yard.Points[0].Id));
        Assert.False(formation.Owns(ArenaTeamBoxCatalog.Prison.Points[0].Id));
        Assert.False(ArenaTeamBoxCatalog.Yard.Owns("arena-railwaystation-tdm-v1-east-01"));
        Assert.False(ArenaTeamBoxCatalog.Prison.Owns("arena-railwaystation-tdm-v1-east-01"));
        Assert.True(ArenaTeamBoxCatalog.Owns("arena-railwaystation-tdm-v1-west-10"));
        Assert.False(ArenaTeamBoxCatalog.Owns("arena_railwaystation-bot-core-04"));
        Assert.True(ArenaTeamBoxCatalog.Applies("arena_railwaystation", "teamdeathmatch"));
        Assert.True(ArenaTeamBoxCatalog.Applies("ARENA_RAILWAYSTATION", "domination"));
        foreach (string mode in new[] { "deathmatch", "gungame", "tactical", "zombie", "", null! })
            Assert.False(ArenaTeamBoxCatalog.Applies("arena_railwaystation", mode));
        Assert.Null(ArenaTeamBoxCatalog.Find("arena_railwaystation_extra"));
        Assert.Null(ArenaTeamBoxCatalog.Find("railwaystation"));
        Assert.Null(ArenaTeamBoxCatalog.Find("skybridge"));
    }

    // The catalogue's donor, destination, anchors, infiltration and exit names against the
    // INSTALLED ArenaMapPort data, not a copy: a MapPort rebuild that moves or renames any of them
    // fails here and names the file.
    [Fact]
    public void InstalledDonorAndOutsideDestinationMatchTheInstalledMapPortRow()
    {
        var root = InstalledBase();
        var rows = root.GetProperty("SpawnPointParams").EnumerateArray().ToArray();
        var donor = Assert.Single(rows, r => r.GetProperty("Id").GetString() == "arena_railwaystation-bot-core-04");
        var formation = ArenaTeamBoxCatalog.RailwayStation;
        var position = donor.GetProperty("Position");
        Assert.Equal(formation.Donor.Id, donor.GetProperty("Id").GetString());
        Assert.Equal(formation.Donor.X, position.GetProperty("x").GetSingle());
        Assert.Equal(formation.Donor.Y, position.GetProperty("y").GetSingle());
        Assert.Equal(formation.Donor.Z, position.GetProperty("z").GetSingle());
        Assert.Equal(formation.Destination.X, position.GetProperty("x").GetSingle());
        Assert.Equal(formation.Destination.Y, position.GetProperty("y").GetSingle());
        Assert.Equal(formation.Destination.Z, position.GetProperty("z").GetSingle());
        // The test fixture is the installed row field for field (zone, core, delay, categories,
        // sides, collider), which is what the mutator's donor check compares.
        var installed = JsonSerializer.Deserialize<SpawnPointParam>(donor.GetRawText())!;
        Assert.Equal(JsonSerializer.Serialize(installed), JsonSerializer.Serialize(Donor()));
        Assert.Equal("BotZone_Main", installed.BotZoneName);
        Assert.Equal(0, installed.CorePointId);
        Assert.Equal(new[] { "Bot", "BotPmc" }, installed.Categories);

        // Every Player row of the map names the infiltration of the formation, and the two team
        // anchors sit on the installed player-usec / player-bear rows (MapPort rounds to 0.01).
        var players = rows.Where(r => r.GetProperty("Categories").EnumerateArray().Any(c => c.GetString() == "Player")).ToArray();
        Assert.NotEmpty(players);
        foreach (var player in players)
            Assert.Equal(formation.Infiltration, player.GetProperty("Infiltration").GetString());
        foreach (var (rowId, anchor) in new[] { ("arena_railwaystation-player-usec", formation.BoothAnchor(true)),
                     ("arena_railwaystation-player-bear", formation.BoothAnchor(false)) })
        {
            var row = Assert.Single(players, r => r.GetProperty("Id").GetString() == rowId).GetProperty("Position");
            Assert.InRange(Math.Abs(anchor.X - row.GetProperty("x").GetSingle()), 0, .006);
            Assert.InRange(Math.Abs(anchor.Y - row.GetProperty("y").GetSingle()), 0, .006);
            Assert.InRange(Math.Abs(anchor.Z - row.GetProperty("z").GetSingle()), 0, .006);
        }
        // The two exits stand in the pockets; their names exist in the installed exits (which list
        // the west gate first), and the formation's own (USEC first) are exactly those two.
        var exits = root.GetProperty("exits").EnumerateArray().Select(e => e.GetProperty("Name").GetString()).ToArray();
        foreach (string name in formation.BoothExits) Assert.Contains(name, exits);
        Assert.Equal(2, exits.Length);
        Assert.Equal(formation.BoothExits.OrderBy(x => x, StringComparer.Ordinal), exits.OrderBy(x => x, StringComparer.Ordinal));
    }

    // The smallest distance of any marker to a face of its own box, pinned per pocket, computed
    // from the literals: east, the lowest margin is vertical, the floor (-0.5627) 1.3798 m above
    // the box floor (-1.9425), and the tightest horizontal distance is 1.6079 m (Usec house (12)
    // from the z max face); west, the floor (0.5273) is 0.8398 m above the box floor (-0.3125) and
    // the tightest horizontal distance is 3.2798 m (Bear house (12) from the x min face). A box
    // that shrinks past a marker or grows past a face shows here.
    [Fact]
    public void SmallestMarkerMarginToItsOwnBoxIsPinned()
    {
        var formation = ArenaTeamBoxCatalog.RailwayStation;
        (float, float, float, float, float, float) east = (69.821f, 82.692f, -1.9425f, 3.6459f, -14.367f, -.240f);
        (float, float, float, float, float, float) west = (-67.360f, -49.560f, -.3125f, 5.2759f, -14.201f, 6.258f);
        foreach (var (usec, box, expectedAll, expectedHorizontal) in new[]
                 { (true, east, 1.3798f, 1.6079f), (false, west, .8398f, 3.2798f) })
        {
            float all = float.MaxValue, horizontal = float.MaxValue;
            foreach (var p in formation.Points.Where(p => p.Usec == usec))
            {
                float[] h = [p.X - box.Item1, box.Item2 - p.X, p.Z - box.Item5, box.Item6 - p.Z];
                float[] v = [p.Y - box.Item3, box.Item4 - p.Y];
                horizontal = Math.Min(horizontal, h.Min());
                all = Math.Min(all, Math.Min(h.Min(), v.Min()));
            }
            Assert.Equal(expectedAll, all, 3);
            Assert.Equal(expectedHorizontal, horizontal, 3);
        }
    }

    // World-aligned interiors (east yaw 90 is an exact AABB; west yaw 0). Every horizontal face is
    // the authored AABB inset by the .35 m capsule radius except the gate side, which is the
    // gate clip (the leaf's pocket-side face + .35 m); y as authored, no cut needed.
    [Theory]
    [InlineData(true, 69.821f, 82.692f, -1.9425f, 3.6459f, -14.367f, -.240f)]
    [InlineData(false, -67.360f, -49.560f, -.3125f, 5.2759f, -14.201f, 6.258f)]
    public void WorldAlignedInteriorRejectsCornersJustOutside(bool usec, float minX, float maxX,
        float minY, float maxY, float minZ, float maxZ)
    {
        var formation = ArenaTeamBoxCatalog.RailwayStation;
        float midX = (minX + maxX) / 2, midY = (minY + maxY) / 2, midZ = (minZ + maxZ) / 2;
        foreach (float x in new[] { minX + .001f, midX, maxX - .001f })
        foreach (float y in new[] { minY + .001f, midY, maxY - .001f })
        foreach (float z in new[] { minZ + .001f, midZ, maxZ - .001f })
            Assert.True(formation.InsideBooth(x, y, z, usec));
        foreach (float x in new[] { minX - .01f, maxX + .01f }) Assert.False(formation.InsideBooth(x, midY, midZ, usec));
        foreach (float y in new[] { minY - .01f, maxY + .01f }) Assert.False(formation.InsideBooth(midX, y, midZ, usec));
        foreach (float z in new[] { minZ - .01f, maxZ + .01f }) Assert.False(formation.InsideBooth(midX, midY, z, usec));
        foreach (float x in new[] { minX - .01f, maxX + .01f })
        foreach (float z in new[] { minZ - .01f, maxZ + .01f })
            Assert.False(formation.InsideBooth(x, midY, z, usec));
        foreach (float y in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            Assert.False(formation.InsideBooth(midX, y, midZ, usec));
        Assert.False(formation.InsideBooth(float.NaN, midY, midZ, usec));
        Assert.False(formation.InsideBooth(midX, midY, float.PositiveInfinity, usec));
        // Neither pocket's start points are in the other box.
        if (usec) Assert.False(formation.InsideBooth(-58.7332f, 0.5343f, -7.279f, true));
        else Assert.False(formation.InsideBooth(75.0898f, -0.5627f, -5.5409f, false));
        // The hall between the pockets (the donor's spot) is in neither box.
        Assert.False(formation.InsideBooth(-0.9f, 1.43f, 30.44f, usec));
        Assert.False(formation.InsideBooth(0f, 0f, -5f, usec));
    }

    // Each pocket is a sealed room behind sliding doors, so the face on the gate side is the gate
    // clip, the leaf's pocket-side face + .35 m. East: the leaf's pocket-side face is 69.471 (it
    // starts at 69.439 on the hall side), so x min is 69.821; the inset authored face 69.349 would
    // lie on the hall side of the closed leaf. West: the leaf's pocket-side face is -49.210, so x
    // max is -49.560 (the inset alone would be -49.432); that face lies 0.010 m inside MapPort's own
    // model edge of the sealed room (-49.55), so a native hold must read the held path corners
    // against it.
    [Fact]
    public void EastGateClipSitsAtTheLeafFacePlusTheCapsuleRadius()
    {
        var formation = ArenaTeamBoxCatalog.RailwayStation;
        Assert.True(formation.InsideBooth(69.83f, 0f, -7f, true));
        Assert.True(formation.InsideBooth(69.822f, 0f, -7f, true));
        Assert.False(formation.InsideBooth(69.81f, 0f, -7f, true));
        Assert.False(formation.InsideBooth(69.6f, 0f, -7f, true));     // inside the closed leaf
        Assert.False(formation.InsideBooth(69.471f, 0f, -7f, true));   // the leaf's pocket-side face
        Assert.False(formation.InsideBooth(69.439f, 0f, -7f, true));   // the leaf's hall-side face
        Assert.False(formation.InsideBooth(69.349f, 0f, -7f, true));   // the inset authored face alone
        Assert.False(formation.InsideBooth(60f, 0f, -7f, true));       // the hall side of the gate
        Assert.False(formation.InsideBooth(69.83f, 0f, -7f, false));
    }

    [Fact]
    public void WestGateClipSitsAtTheLeafFacePlusTheCapsuleRadius()
    {
        var formation = ArenaTeamBoxCatalog.RailwayStation;
        Assert.True(formation.InsideBooth(-49.57f, 0f, -4f, false));
        Assert.True(formation.InsideBooth(-49.561f, 0f, -4f, false));
        Assert.False(formation.InsideBooth(-49.55f, 0f, -4f, false));  // MapPort's own model edge of the room
        Assert.False(formation.InsideBooth(-49.432f, 0f, -4f, false)); // the inset authored face alone
        Assert.False(formation.InsideBooth(-49.210f, 0f, -4f, false)); // the leaf's pocket-side face
        Assert.False(formation.InsideBooth(-45f, 0f, -4f, false));     // the hall side of the gate
        Assert.False(formation.InsideBooth(-49.57f, 0f, -4f, true));
    }

    // Heights as authored: the east band -1.9425 .. 3.6459 holds its floor (-0.5627), the west
    // band -0.3125 .. 5.2759 holds its floor (0.5273 .. 0.5423); neither is cut.
    [Fact]
    public void HeightBandsAreTheAuthoredOnes()
    {
        var formation = ArenaTeamBoxCatalog.RailwayStation;
        Assert.True(formation.InsideBooth(75f, -1.94f, -7f, true));
        Assert.False(formation.InsideBooth(75f, -1.95f, -7f, true));
        Assert.True(formation.InsideBooth(75f, 3.64f, -7f, true));
        Assert.False(formation.InsideBooth(75f, 3.65f, -7f, true));
        Assert.True(formation.InsideBooth(-58f, -0.31f, -4f, false));
        Assert.False(formation.InsideBooth(-58f, -0.32f, -4f, false));
        Assert.True(formation.InsideBooth(-58f, 5.27f, -4f, false));
        Assert.False(formation.InsideBooth(-58f, 5.28f, -4f, false));
    }

    [Theory]
    [InlineData(4)] [InlineData(8)] [InlineData(20)]
    public void ProtectedCloneAddsIndependentRecordsOnceAndPreservesEveryNativeRecord(int total)
    {
        var original = Map();
        string sourceBefore = JsonSerializer.Serialize(original);
        var clone = JsonSerializer.Deserialize<LocationBase>(sourceBefore)!;
        // Even a shallow-cloned collection must not leak per-raid markers or
        // nested collider edits into the ordinary map's source records.
        clone.SpawnPointParams = original.SpawnPointParams;
        var native = original.SpawnPointParams!.ToArray();
        ArenaLocationMutator.Mutate(clone, new(), new(), "teamdeathmatch", participants: total);
        ArenaLocationMutator.ValidateParticipantPopulation(clone, "arena_railwaystation", "teamdeathmatch", total);
        Assert.Equal(sourceBefore, JsonSerializer.Serialize(original));
        Assert.Equal(22, clone.SpawnPointParams!.Count());
        foreach (var point in native)
            Assert.Same(point, clone.SpawnPointParams!.Single(p => p.Id == point.Id));
        foreach (var spec in ArenaTeamBoxCatalog.RailwayStation.Points)
        {
            var point = clone.SpawnPointParams!.Single(p => p.Id == spec.Id);
            Assert.NotSame(native[0], point);
            Assert.NotSame(native[0].ColliderParams, point.ColliderParams);
            Assert.Equal(spec.X, point.Position!.Value.X); Assert.Equal(spec.Y, point.Position.Value.Y);
            Assert.Equal(spec.Z, point.Position.Value.Z);
            // Independent of NativeYaw: every authored Skybridge yaw lies in 0..359.99,
            // where the native Euler equivalent is the authored value itself.
            Assert.InRange(spec.Yaw, 0f, 359.99f);
            Assert.Equal(spec.Yaw, point.Rotation);
            Assert.Equal(new[] { "Player", "Bot", "BotPmc" }, point.Categories);
            Assert.Equal(new[] { spec.Usec ? "Usec" : "Bear" }, point.Sides);
            Assert.Equal("ArenaRailwayStation", point.Infiltration); Assert.Equal("BotZone_Main", point.BotZoneName);
            Assert.Equal(0, point.CorePointId); Assert.Equal(4, point.DelayToCanSpawnSec);
            using var json = JsonDocument.Parse(JsonSerializer.Serialize(point));
            var collider = json.RootElement.GetProperty("ColliderParams");
            Assert.Equal("SpawnSphereParams", collider.GetProperty("_parent").GetString());
            Assert.Equal(.8f, collider.GetProperty("_props").GetProperty("Radius").GetSingle());
            var center = collider.GetProperty("_props").GetProperty("Center");
            foreach (string axis in new[] { "x", "y", "z" }) Assert.Equal(0f, center.GetProperty(axis).GetSingle());
        }
        string once = JsonSerializer.Serialize(clone);
        ArenaLocationMutator.Mutate(clone, new(), new(), "teamdeathmatch", participants: total);
        Assert.Equal(once, JsonSerializer.Serialize(clone));
        Assert.Equal(sourceBefore, JsonSerializer.Serialize(original));
    }

    [Fact]
    public void DominationUsesTheSameTwentyPrivateRecords()
    {
        var map = Map();
        string sourceBefore = JsonSerializer.Serialize(map);
        var clone = JsonSerializer.Deserialize<LocationBase>(sourceBefore)!;
        ArenaLocationMutator.Mutate(clone, new(), new(), "domination", participants: 8);
        ArenaLocationMutator.ValidateParticipantPopulation(clone, "arena_railwaystation", "domination", 8);
        Assert.Equal(22, clone.SpawnPointParams!.Count());
        Assert.Equal(ArenaTeamBoxCatalog.RailwayStation.Points.Select(p => p.Id).OrderBy(id => id, StringComparer.Ordinal),
            clone.SpawnPointParams!.Where(p => ArenaTeamBoxCatalog.RailwayStation.Owns(p.Id)).Select(p => p.Id!)
                .OrderBy(id => id, StringComparer.Ordinal));
        Assert.Equal(sourceBefore, JsonSerializer.Serialize(map));
    }

    [Theory]
    [InlineData("missing")] [InlineData("unknown")] [InlineData("duplicate")]
    [InlineData("position-x")] [InlineData("position-y")] [InlineData("position-z")]
    [InlineData("side")] [InlineData("category")] [InlineData("infiltration")]
    [InlineData("zone")] [InlineData("core")] [InlineData("collider")]
    [InlineData("rotation")] [InlineData("delay")] [InlineData("foreign-equator")]
    [InlineData("foreign-bowl")] [InlineData("foreign-iceberg")] [InlineData("foreign-chopshop")]
    [InlineData("foreign-yard")] [InlineData("foreign-prison")]
    public void FinalResponseRejectsChangedMissingAndForeignMarkersWithoutRepair(string fault)
    {
        var map = Map();
        ArenaLocationMutator.Mutate(map, new(), new(), "teamdeathmatch", participants: 8);
        var points = map.SpawnPointParams!.ToList();
        var point = points.Single(p => p.Id == "arena-railwaystation-tdm-v1-east-01");
        switch (fault)
        {
            case "missing": points.Remove(point); break;
            case "unknown": points.Add(point with { Id = "arena-railwaystation-tdm-v1-east-11" }); break;
            case "duplicate": points.Add(point with { }); break;
            case "position-x": point.Position = new Vector3(point.Position!.Value.X + .01f, point.Position.Value.Y, point.Position.Value.Z); break;
            case "position-y": point.Position = new Vector3(point.Position!.Value.X, point.Position.Value.Y + .01f, point.Position.Value.Z); break;
            case "position-z": point.Position = new Vector3(point.Position!.Value.X, point.Position.Value.Y, point.Position.Value.Z + .01f); break;
            case "side": point.Sides = ["Bear"]; break;
            case "category": point.Categories = ["Bot", "BotPmc"]; break;
            case "infiltration": point.Infiltration = "ArenaBowl"; break;
            case "zone": point.BotZoneName = "other"; break;
            case "core": point.CorePointId = 10; break;
            case "collider": point.ColliderParams = Donor().ColliderParams; break;
            case "rotation": point.Rotation = 0; break;
            case "delay": point.DelayToCanSpawnSec = 1; break;
            case "foreign-equator": points.Add(point with { Id = ArenaEquatorTeamSpawns.Points[0].Id }); break;
            case "foreign-bowl": points.Add(point with { Id = ArenaTeamBoxCatalog.Bowl.Points[0].Id }); break;
            case "foreign-iceberg": points.Add(point with { Id = ArenaTeamBoxCatalog.Iceberg.Points[0].Id }); break;
            case "foreign-chopshop": points.Add(point with { Id = ArenaTeamBoxCatalog.AutoService.Points[0].Id }); break;
            case "foreign-yard": points.Add(point with { Id = ArenaTeamBoxCatalog.Yard.Points[0].Id }); break;
            case "foreign-prison": points.Add(point with { Id = ArenaTeamBoxCatalog.Prison.Points[0].Id }); break;
        }
        map.SpawnPointParams = points;
        string changed = JsonSerializer.Serialize(map);
        Assert.Throws<InvalidOperationException>(() => ArenaLocationMutator.ValidateParticipantPopulation(
            map, "arena_railwaystation", "teamdeathmatch", 8));
        Assert.Equal(changed, JsonSerializer.Serialize(map));
        if (fault != "missing")
        {
            Assert.Throws<InvalidOperationException>(() => ArenaLocationMutator.Mutate(
                map, new(), new(), "teamdeathmatch", participants: 8));
            Assert.Equal(changed, JsonSerializer.Serialize(map));
        }
    }

    [Theory]
    [InlineData("arena_equator")] [InlineData("arena_bay5")] [InlineData("arena_airpit")]
    [InlineData("arena_bowl")] [InlineData("arena_iceberg")] [InlineData("arena_autoservice")]
    [InlineData("arena_yard")] [InlineData("arena_prison")]
    public void ForeignPrivateMarkerCannotEnterTheSkybridgeFormation(string foreignMap)
    {
        var foreign = ArenaTeamBoxCatalog.Find(foreignMap)!;
        var map = Map();
        map.SpawnPointParams = [Donor(), Donor() with { Id = foreign.Points[0].Id }];
        string before = JsonSerializer.Serialize(map);
        Assert.Throws<InvalidOperationException>(() => ArenaLocationMutator.Mutate(
            map, new(), new(), "teamdeathmatch", participants: 8));
        Assert.Equal(before, JsonSerializer.Serialize(map));
    }

    [Theory]
    [InlineData("missing")] [InlineData("duplicate")] [InlineData("id")]
    [InlineData("position-x")] [InlineData("position-y")] [InlineData("position-z")]
    [InlineData("zone")] [InlineData("core")] [InlineData("category")]
    [InlineData("additional-category")] [InlineData("delay")] [InlineData("collider")]
    public void ChangedNativeDonorFailsBeforeMutatingAnyRaidData(string fault)
    {
        var map = Map(); var points = map.SpawnPointParams!.ToList(); var donor = points[0];
        switch (fault)
        {
            case "missing": points.Remove(donor); break;
            case "duplicate": points.Add(donor with { }); break;
            case "id": donor.Id = "arena_railwaystation-bot-core-03"; break;
            case "position-x": donor.Position = new Vector3(-0.901f, 1.43f, 30.44f); break;
            case "position-y": donor.Position = new Vector3(-0.9f, 1.431f, 30.44f); break;
            case "position-z": donor.Position = new Vector3(-0.9f, 1.43f, 30.441f); break;
            case "zone": donor.BotZoneName = "other"; break;
            case "core": donor.CorePointId = 1; break;
            case "category": donor.Categories = ["Bot"]; break;
            case "additional-category": donor.Categories = ["Bot", "BotPmc", "Player"]; break;
            case "delay": donor.DelayToCanSpawnSec = 3; break;
            case "collider": donor.ColliderParams = null; break;
        }
        map.SpawnPointParams = points; string before = JsonSerializer.Serialize(map);
        Assert.Throws<InvalidOperationException>(() => ArenaLocationMutator.Mutate(
            map, new(), new(), "teamdeathmatch", participants: 8));
        Assert.Equal(before, JsonSerializer.Serialize(map));
    }

    [Theory]
    [InlineData("deathmatch")] [InlineData("gungame")]
    [InlineData("tactical")] [InlineData("zombie")]
    public void OtherModesKeepNativeMarkersAndDoNotRequireTeamBoxDonor(string mode)
    {
        var map = Map();
        map.SpawnPointParams = map.SpawnPointParams!.Where(p => p.Id != "arena_railwaystation-bot-core-04").ToList();
        string before = JsonSerializer.Serialize(map.SpawnPointParams);
        ArenaLocationMutator.Mutate(map, new(), new(), mode,
            participants: mode is "deathmatch" or "gungame" ? 24 : null);
        Assert.Equal(before, JsonSerializer.Serialize(map.SpawnPointParams));
        Assert.DoesNotContain(map.SpawnPointParams!, p => ArenaTeamBoxCatalog.Owns(p.Id));
    }

    [Fact]
    public void MissingModeRejectsWithoutTouchingNativeMap()
    {
        var map = Map(); string before = JsonSerializer.Serialize(map);
        Assert.Throws<InvalidOperationException>(() => ArenaLocationMutator.Mutate(map, new(), new(), null));
        Assert.Equal(before, JsonSerializer.Serialize(map));
    }

    [Theory]
    [InlineData(null)] [InlineData(2)] [InlineData(3)] [InlineData(5)]
    [InlineData(19)] [InlineData(21)] [InlineData(22)] [InlineData(24)]
    public void InvalidOrOmittedParticipantTotalFailsBeforeAddingAnyMarkers(int? total)
    {
        var map = Map(); string before = JsonSerializer.Serialize(map);
        Assert.False(ArenaParticipantPolicy.TryResolve("arena_railwaystation", "teamdeathmatch", false, false,
            total, out var selected, out var reason));
        Assert.Null(selected); Assert.False(string.IsNullOrWhiteSpace(reason));
        Assert.Throws<InvalidOperationException>(() => ArenaLocationMutator.Mutate(
            map, new(), new(), "teamdeathmatch", participants: total));
        Assert.Equal(before, JsonSerializer.Serialize(map));
    }
}
