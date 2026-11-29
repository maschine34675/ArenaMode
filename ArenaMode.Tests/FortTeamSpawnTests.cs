using System.Text.Json;
using ArenaMode.Server;
using ArenaMode.Server.Services;
using ArenaMode.Shared;
using SPTarkov.Server.Core.Models.Eft.Common;

namespace ArenaMode.Tests;

public sealed class FortTeamSpawnTests
{
    // Frozen Fort TeamFight evidence (prison.modes.json of ArenaMapPort's unreleased feature/v1.0.0;
    // arena_prison, Arena's name Fort). USEC = the ten "Usec house" markers of the north pocket
    // (SPAWNS/SPAWN_BOUND_DEFENCE, the tower floor at y about 4.1), BEAR = the ten "Bear house"
    // markers of the south pocket (SPAWNS/SPAWN_BOUND_FIGHTER, y about -0.46), each in ascending
    // marker order (5..14); marker (n) is point n - 4. X/Y/Z and yaw are the markers' own: no
    // height is substituted. Every number is MapPort's, not yet measured natively in Arena, and
    // the lead's decision of 2026-11-29, not confirmed by the owner.
    private static readonly (float X, float Y, float Z, float Yaw)[] OriginalPoints =
    [
        (1.5848f, 4.1083f, -3.674f, 180.3192f),
        (-0.2202f, 4.1723f, -1.868f, 178.2442f),
        (3.1978f, 4.1793f, -1.5f, 177.3113f),
        (0.1218f, 4.1393f, -5.589f, 178.2446f),
        (2.9408f, 4.1413f, -5.695f, 178.2447f),
        (3.1698f, 4.1413f, 0.924f, 178.2447f),
        (-0.2152f, 4.1413f, 1.136f, 156.4048f),
        (2.9448f, 4.1413f, 3.886f, 190.0521f),
        (0.5348f, 4.1413f, 3.316f, 174.4831f),
        (1.9048f, 4.1413f, 5.466f, 174.4831f),
        (-0.5882f, -0.4587f, -104.329f, 326.5087f),
        (-4.6452f, -0.4577f, -104.344f, 342.5384f),
        (-15.3092f, -0.4457f, -97.9759f, 93.1341f),
        (-14.9642f, -0.4547f, -101.393f, 70.3582f),
        (-0.9002f, -0.4577f, -107.857f, 331.4964f),
        (3.3398f, -0.4587f, -102.568f, 221.5088f),
        (-1.3022f, -0.4587f, -112.544f, 3.906f),
        (-11.2352f, -0.4587f, -97.804f, 111.4523f),
        (-19.2652f, -0.4587f, -96.216f, 108.9875f),
        (-19.1422f, -0.4587f, -100.562f, 78.3513f),
    ];

    private const string InstalledRoot = @"D:\SPT41\SPT_Runtime\user\mods\ArenaMapPort\db\arena_prison";

    // The installed arena_prison-bot-core-01 row of ArenaMapPort (the donor of Fort). The test
    // InstalledDonorAndOutsideDestinationMatchTheInstalledMapPortRow pins it against the installed
    // base.json itself.
    internal static SpawnPointParam Donor() => JsonSerializer.Deserialize<SpawnPointParam>("""
        {"Id":"arena_prison-bot-core-01","Position":{"x":5.45,"y":4.14,"z":-45.82},"Rotation":0,
        "BotZoneName":"BotZone_Main","CorePointId":0,"DelayToCanSpawnSec":4,
        "Categories":["Bot","BotPmc"],"Sides":["Savage"],"Infiltration":"",
        "ColliderParams":{"_parent":"SpawnSphereParams","_props":{"Center":{"x":0,"y":0,"z":0},"Radius":25}}}
        """)!;

    private static LocationBase Map() => new()
    {
        Id = ArenaMapCatalog.PrisonId,
        SpawnPointParams = [Donor(), Donor() with { Id = "unrelated-native-marker" }],
        Waves = [], BossLocationSpawn = [], BotLocationModifier = new(),
    };

    private static JsonElement InstalledBase()
    {
        string path = Path.Combine(InstalledRoot, "base.json");
        if (!File.Exists(path))
            throw new InvalidOperationException(
                $"Installed Fort data is missing: {path}. Install an ArenaMapPort build that ships arena_prison.");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.Clone();
    }

    // The oriented south box: local axes from the authored yaw, the inverse of Bounds.Contains.
    private const double SouthYaw = 285.2254, SouthOriginX = -9.0134, SouthOriginZ = -103.4461;
    private static (float X, float Z) SouthWorld(double localX, double localZ)
    {
        double cos = Math.Cos(SouthYaw * Math.PI / 180), sin = Math.Sin(SouthYaw * Math.PI / 180);
        return ((float)(SouthOriginX + cos * localX + sin * localZ), (float)(SouthOriginZ - sin * localX + cos * localZ));
    }
    private static (double X, double Z) SouthLocal(float x, float z)
    {
        double cos = Math.Cos(SouthYaw * Math.PI / 180), sin = Math.Sin(SouthYaw * Math.PI / 180);
        double dx = x - SouthOriginX, dz = z - SouthOriginZ;
        return (cos * dx - sin * dz, sin * dx + cos * dz);
    }

    [Fact]
    public void CatalogRetainsAllTwentyOriginalPositionsFactionsAndYaws()
    {
        var formation = ArenaTeamBoxCatalog.Prison;
        Assert.Same(formation, ArenaTeamBoxCatalog.Find("ARENA_PRISON"));
        Assert.Same(formation, ArenaTeamBoxCatalog.Find("Arena_Prison"));
        Assert.Same(formation, ArenaTeamBoxCatalog.Find(ArenaMapCatalog.PrisonId));
        Assert.Equal("arena_prison", formation.MapId);
        Assert.Equal("Fort", formation.DisplayName);
        Assert.Equal("arena-prison-tdm-v1-", formation.IdPrefix);
        Assert.Equal("ArenaPrison", formation.Infiltration);
        Assert.Equal("USEC north / BEAR south", formation.TeamDescription);
        Assert.Equal("BotZone_Main", formation.Zone);
        Assert.Equal(0, formation.CorePointId);
        Assert.Equal(10, formation.CapacityPerTeam);
        Assert.Equal(20, formation.MaximumParticipants);
        Assert.Equal(20, formation.Points.Count);
        Assert.Equal(20, formation.Points.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count());
        for (int i = 0; i < OriginalPoints.Length; i++)
        {
            bool usec = i < 10;
            string id = $"arena-prison-tdm-v1-{(usec ? "north" : "south")}-{i % 10 + 1:00}";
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
        // The north pocket is the tower floor (4.1083 .. 4.1793), the south one the tower room
        // (-0.4587 .. -0.4457): the whole catalogue lies between -0.4587 and 4.1793.
        Assert.Equal(-0.4587f, formation.Points.Min(p => p.Y));
        Assert.Equal(4.1793f, formation.Points.Max(p => p.Y));
        Assert.Equal(4.1083f, formation.Points.Where(p => p.Usec).Min(p => p.Y));
        Assert.Equal(-0.4457f, formation.Points.Where(p => !p.Usec).Max(p => p.Y));
        Assert.Equal(new[] { "Fort North Gate", "Fort South Gate" }, formation.BoothExits);
        // Usec house (9) = MapPort player-usec (north-05, index 4); Bear house (6) = MapPort
        // player-bear (south-02, index 11). MapPort's two "All" rows are Usec house (5) and
        // Bear house (9), which are not anchors.
        Assert.Same(formation.Points[4], formation.BoothAnchor(true));
        Assert.Same(formation.Points[11], formation.BoothAnchor(false));
        Assert.Equal("arena-prison-tdm-v1-north-05", formation.BoothAnchor(true).Id);
        Assert.Equal("arena-prison-tdm-v1-south-02", formation.BoothAnchor(false).Id);
        Assert.Equal((2.9408f, 4.1413f, -5.695f), (formation.BoothAnchor(true).X, formation.BoothAnchor(true).Y, formation.BoothAnchor(true).Z));
        Assert.Equal((-4.6452f, -0.4577f, -104.344f), (formation.BoothAnchor(false).X, formation.BoothAnchor(false).Y, formation.BoothAnchor(false).Z));
        Assert.True(formation.BoothAnchor(true).Usec);
        Assert.False(formation.BoothAnchor(false).Usec);
        Assert.Equal("arena_prison-bot-core-01", formation.Donor.Id);
        Assert.Equal((5.45f, 4.14f, -45.82f), (formation.Donor.X, formation.Donor.Y, formation.Donor.Z));
        Assert.Equal((5.45f, 4.14f, -45.82f), (formation.Destination.X, formation.Destination.Y, formation.Destination.Z));
        Assert.Equal(string.Empty, formation.Destination.Id);
        foreach (bool usec in new[] { true, false })
            Assert.False(formation.InsideBooth(formation.Destination.X, formation.Destination.Y, formation.Destination.Z, usec));
        // Every MapPort build that ships Fort exposes GatesOpen, so there is no legacy minimum. The
        // gates are short linear drives (north portcullis 2.1 s, south gate 2.0 s at drive scale
        // 1.0), so the ordinary ten-second watchdog stays (Block's and Chop Shop's is fifteen).
        Assert.Equal(0f, formation.MinimumGateOpeningSeconds);
        Assert.Equal(10f, formation.GateOpeningTimeoutSeconds);
        Assert.Null(formation.Find("arena-prison-tdm-v1-north-11"));
        Assert.Null(formation.Find("arena-prison-tdm-v1-south-00"));
        Assert.Null(formation.Find("arena-prison-tdm-v1-south-05 "));
        Assert.False(formation.Owns(ArenaEquatorTeamSpawns.Points[0].Id));
        Assert.False(formation.Owns(ArenaTeamBoxCatalog.Iceberg.Points[0].Id));
        Assert.False(formation.Owns(ArenaTeamBoxCatalog.AutoService.Points[0].Id));
        Assert.False(formation.Owns(ArenaTeamBoxCatalog.Yard.Points[0].Id));
        Assert.False(formation.Owns(ArenaTeamBoxCatalog.RailwayStation.Points[0].Id));
        Assert.False(ArenaTeamBoxCatalog.Yard.Owns("arena-prison-tdm-v1-north-01"));
        Assert.False(ArenaTeamBoxCatalog.RailwayStation.Owns("arena-prison-tdm-v1-north-01"));
        Assert.True(ArenaTeamBoxCatalog.Owns("arena-prison-tdm-v1-south-10"));
        Assert.False(ArenaTeamBoxCatalog.Owns("arena_prison-bot-core-01"));
        Assert.True(ArenaTeamBoxCatalog.Applies("arena_prison", "teamdeathmatch"));
        Assert.True(ArenaTeamBoxCatalog.Applies("ARENA_PRISON", "domination"));
        foreach (string mode in new[] { "deathmatch", "gungame", "tactical", "zombie", "", null! })
            Assert.False(ArenaTeamBoxCatalog.Applies("arena_prison", mode));
        Assert.Null(ArenaTeamBoxCatalog.Find("arena_prison_extra"));
        Assert.Null(ArenaTeamBoxCatalog.Find("prison"));
        Assert.Null(ArenaTeamBoxCatalog.Find("fort"));
    }

    // The catalogue's donor, destination, anchors, infiltration and exit names against the
    // INSTALLED ArenaMapPort data, not a copy: a MapPort rebuild that moves or renames any of them
    // fails here and names the file. The Domination and presentation numbers are not read here.
    [Fact]
    public void InstalledDonorAndOutsideDestinationMatchTheInstalledMapPortRow()
    {
        var root = InstalledBase();
        var rows = root.GetProperty("SpawnPointParams").EnumerateArray().ToArray();
        var donor = Assert.Single(rows, r => r.GetProperty("Id").GetString() == "arena_prison-bot-core-01");
        var formation = ArenaTeamBoxCatalog.Prison;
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
        foreach (var (rowId, anchor) in new[] { ("arena_prison-player-usec", formation.BoothAnchor(true)),
                     ("arena_prison-player-bear", formation.BoothAnchor(false)) })
        {
            var row = Assert.Single(players, r => r.GetProperty("Id").GetString() == rowId).GetProperty("Position");
            Assert.InRange(Math.Abs(anchor.X - row.GetProperty("x").GetSingle()), 0, .006);
            Assert.InRange(Math.Abs(anchor.Y - row.GetProperty("y").GetSingle()), 0, .006);
            Assert.InRange(Math.Abs(anchor.Z - row.GetProperty("z").GetSingle()), 0, .006);
        }
        // The two exits stand in the pockets; their names exist in the installed exits, and the
        // formation's own (USEC first) are exactly those two.
        var exits = root.GetProperty("exits").EnumerateArray().Select(e => e.GetProperty("Name").GetString()).ToArray();
        foreach (string name in formation.BoothExits) Assert.Contains(name, exits);
        Assert.Equal(2, exits.Length);
        Assert.Equal(formation.BoothExits.OrderBy(x => x, StringComparer.Ordinal), exits.OrderBy(x => x, StringComparer.Ordinal));
    }

    // The smallest distance of any marker to a face of its own box, pinned per pocket, computed
    // from the literals: north, the tightest face is the gate clip (z -6.598), 0.903 m from Usec
    // house (9) (z -5.695), and the lowest marker (4.1083) is 1.8046 m above the box floor
    // (2.3037); south (local axes of the oriented box), the tightest face is the top cut (2.5),
    // 2.9457 m above Bear house (7) (y -0.4457), and the tightest horizontal distance is 3.3677 m.
    // A box that shrinks past a marker or grows past a face shows here.
    [Fact]
    public void SmallestMarkerMarginToItsOwnBoxIsPinned()
    {
        var formation = ArenaTeamBoxCatalog.Prison;
        (float, float, float, float, float, float) north = (-4.226f, 8.128f, 2.3037f, 6.5f, -6.598f, 8.656f);
        float all = float.MaxValue, horizontal = float.MaxValue;
        foreach (var p in formation.Points.Where(p => p.Usec))
        {
            float[] h = [p.X - north.Item1, north.Item2 - p.X, p.Z - north.Item5, north.Item6 - p.Z];
            float[] v = [p.Y - north.Item3, north.Item4 - p.Y];
            horizontal = Math.Min(horizontal, h.Min());
            all = Math.Min(all, Math.Min(h.Min(), v.Min()));
        }
        Assert.Equal(.903f, all, 3);
        Assert.Equal(.903f, horizontal, 3);

        double southAll = double.MaxValue, southHorizontal = double.MaxValue;
        foreach (var p in formation.Points.Where(p => !p.Usec))
        {
            var (lx, lz) = SouthLocal(p.X, p.Z);
            double[] h = [lx + 10.1212, 10.1212 - lx, lz + 16.56735, 16.56735 - lz];
            double[] v = [p.Y + 4.9377, 2.5 - p.Y];
            southHorizontal = Math.Min(southHorizontal, h.Min());
            southAll = Math.Min(southAll, Math.Min(h.Min(), v.Min()));
        }
        Assert.Equal(2.9457, southAll, 3);
        Assert.Equal(3.3677, southHorizontal, 3);
    }

    // World-aligned north interior (the authored bound has yaw 179.9999, treated as Iceberg's).
    // Every horizontal face is the authored AABB inset by the .35 m capsule radius except the gate
    // side, z -6.598 = the portcullis leaf's pocket-side face -6.948 + .35; the top is cut at 6.5
    // below the separate ledges (6.90) and the deck (9.85), the bottom is the authored 2.3037.
    [Fact]
    public void NorthInteriorRejectsCornersJustOutside()
    {
        var formation = ArenaTeamBoxCatalog.Prison;
        float minX = -4.226f, maxX = 8.128f, minY = 2.3037f, maxY = 6.5f, minZ = -6.598f, maxZ = 8.656f;
        float midX = (minX + maxX) / 2, midY = (minY + maxY) / 2, midZ = (minZ + maxZ) / 2;
        foreach (float x in new[] { minX + .001f, midX, maxX - .001f })
        foreach (float y in new[] { minY + .001f, midY, maxY - .001f })
        foreach (float z in new[] { minZ + .001f, midZ, maxZ - .001f })
            Assert.True(formation.InsideBooth(x, y, z, true));
        foreach (float x in new[] { minX - .01f, maxX + .01f }) Assert.False(formation.InsideBooth(x, midY, midZ, true));
        foreach (float y in new[] { minY - .01f, maxY + .01f }) Assert.False(formation.InsideBooth(midX, y, midZ, true));
        foreach (float z in new[] { minZ - .01f, maxZ + .01f }) Assert.False(formation.InsideBooth(midX, midY, z, true));
        foreach (float x in new[] { minX - .01f, maxX + .01f })
        foreach (float z in new[] { minZ - .01f, maxZ + .01f })
            Assert.False(formation.InsideBooth(x, midY, z, true));
        foreach (float y in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
            Assert.False(formation.InsideBooth(midX, y, midZ, true));
        Assert.False(formation.InsideBooth(float.NaN, midY, midZ, true));
        Assert.False(formation.InsideBooth(midX, midY, float.PositiveInfinity, true));
        // The gate clip: z -6.59 (a held path's corner beside the leaf) is inside, z -6.61 is
        // outside, and everything past the leaf (its pocket-side face -6.948, the authored z
        // minimum -7.6964 reaching 0.68 m beyond its outer face) is outside.
        Assert.True(formation.InsideBooth(1f, 4.2f, -6.59f, true));
        Assert.False(formation.InsideBooth(1f, 4.2f, -6.61f, true));
        Assert.False(formation.InsideBooth(1f, 4.2f, -6.948f, true));
        Assert.False(formation.InsideBooth(1f, 4.2f, -7.0f, true));
        Assert.False(formation.InsideBooth(1f, 4.2f, -7.6f, true));
        Assert.False(formation.InsideBooth(1f, 4.2f, -7.6964f, true));
        // The top cut at 6.5: the pocket floor (4.15 .. 4.55) is inside, the separate ledges at
        // 6.90 and the deck at 9.85 above are outside, the authored floor 2.3037 bounds it below.
        Assert.True(formation.InsideBooth(1f, 4.15f, 1f, true));
        Assert.True(formation.InsideBooth(1f, 4.55f, 1f, true));
        Assert.True(formation.InsideBooth(1f, 6.499f, 1f, true));
        Assert.False(formation.InsideBooth(1f, 6.9f, 1f, true));
        Assert.False(formation.InsideBooth(1f, 9.85f, 1f, true));
        Assert.True(formation.InsideBooth(1f, 2.31f, 1f, true));
        Assert.False(formation.InsideBooth(1f, 2.30f, 1f, true));
        // The south pocket's start points are not in the north box, and the south room is far below.
        Assert.False(formation.InsideBooth(-0.5882f, -0.4587f, -104.329f, true));
        Assert.False(formation.InsideBooth(1f, -0.4f, 1f, true));
    }

    // The south box is ROTATED (yaw 285.2254): an oriented Bounds like Bowl's, origin (-9.0134,
    // -103.4461), local half sizes 10.1212 x 16.56735 (authored size / 2 - .35), y -4.9377 (the
    // authored bottom) .. 2.5 (cut below the upper storey at 3.35; the pocket floor is -0.46 .. 0.40).
    [Fact]
    public void SouthOrientedInteriorRejectsFacesJustOutsideThroughWorldPoints()
    {
        var formation = ArenaTeamBoxCatalog.Prison;
        const double halfX = 10.1212, halfZ = 16.56735;
        const float y = 0f;
        foreach (double lx in new[] { -halfX + .01, 0, halfX - .01 })
        foreach (double lz in new[] { -halfZ + .01, 0, halfZ - .01 })
        {
            var (x, z) = SouthWorld(lx, lz);
            Assert.True(formation.InsideBooth(x, y, z, false), $"local ({lx}, {lz}) inside");
            Assert.False(formation.InsideBooth(x, y, z, true));
        }
        foreach (double lx in new[] { -halfX - .01, halfX + .01 })
        {
            var (x, z) = SouthWorld(lx, 0);
            Assert.False(formation.InsideBooth(x, y, z, false), $"local x {lx} outside");
        }
        foreach (double lz in new[] { -halfZ - .01, halfZ + .01 })
        {
            var (x, z) = SouthWorld(0, lz);
            Assert.False(formation.InsideBooth(x, y, z, false), $"local z {lz} outside");
        }
        foreach (double lx in new[] { -halfX - .01, halfX + .01 })
        foreach (double lz in new[] { -halfZ - .01, halfZ + .01 })
        {
            var (x, z) = SouthWorld(lx, lz);
            Assert.False(formation.InsideBooth(x, y, z, false));
        }
        // The origin is the box centre; the height band is -4.9377 .. 2.5.
        Assert.True(formation.InsideBooth(-9.0134f, y, -103.4461f, false));
        Assert.True(formation.InsideBooth(-9.0134f, -4.937f, -103.4461f, false));
        Assert.False(formation.InsideBooth(-9.0134f, -4.94f, -103.4461f, false));
        Assert.True(formation.InsideBooth(-9.0134f, 2.499f, -103.4461f, false));
        Assert.False(formation.InsideBooth(-9.0134f, 2.501f, -103.4461f, false));
        // Pocket floor (-0.46 .. 0.40) inside, the upper storey (3.35) outside.
        Assert.True(formation.InsideBooth(-9.0134f, -0.46f, -103.4461f, false));
        Assert.True(formation.InsideBooth(-9.0134f, 0.40f, -103.4461f, false));
        Assert.False(formation.InsideBooth(-9.0134f, 3.35f, -103.4461f, false));
        foreach (float bad in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            Assert.False(formation.InsideBooth(-9.0134f, bad, -103.4461f, false));
            Assert.False(formation.InsideBooth(bad, y, -103.4461f, false));
            Assert.False(formation.InsideBooth(-9.0134f, y, bad, false));
        }
        // It is the rotated interior, not its larger world AABB: the AABB corners lie outside.
        // The oriented box's world extent is x -27.657 .. 9.630, z -117.563 .. -89.329.
        foreach (var (x, z) in new[] { (9.6f, -89.4f), (-27.6f, -117.5f), (9.6f, -117.5f), (-27.6f, -89.4f) })
            Assert.False(formation.InsideBooth(x, y, z, false), $"AABB corner ({x}, {z}) outside");
        // The north pocket is not in the south box.
        Assert.False(formation.InsideBooth(1.5848f, 4.1083f, -3.674f, false));
    }

    // Known and accepted gap, by decision: the south box has NO gate clip (Bounds cannot put a
    // world-aligned cut on an oriented box, the gate leaf itself is yawed 8.72 degrees), so the
    // 38.2 m2 of yard in front of the south gate (x -21.30 .. -3.60, y -0.45 .. 0.71, z -95.60 ..
    // -90.00, on the main component) lie inside the box. They cannot lie on a complete local path
    // while the gate is held; they only remove pickup seeds there. Native check item.
    [Theory]
    [InlineData(-15f, -92f)]
    [InlineData(-15f, -93f)]
    [InlineData(-20f, -93f)]
    [InlineData(-12.5f, -95f)]
    [InlineData(-8f, -93.5f)]   // two metres in front of the gate leaf's west part (leaf x -8.9 .. -2.8, z -95.5)
    public void SouthYardStripInFrontOfTheGateIsInsideTheBoxByDecision(float x, float z)
    {
        var formation = ArenaTeamBoxCatalog.Prison;
        Assert.True(formation.InsideBooth(x, 0f, z, false));
        Assert.True(formation.InsideBooth(x, -.45f, z, false));
        Assert.True(formation.InsideBooth(x, .71f, z, false));
        var (lx, lz) = SouthLocal(x, z);
        Assert.InRange(lx, -10.1212, 10.1212);
        Assert.InRange(lz, -16.56735, 16.56735);
        Assert.False(formation.InsideBooth(x, 0f, z, true));
    }

    // Past the leaf's east end the inset box already stops short of the yard: the strip east of
    // x -3.6 and the gate's east end lie outside (the box stops 0.35 m inside the authored face).
    [Theory]
    [InlineData(-4f, -93.5f)]
    [InlineData(-2f, -93.5f)]
    [InlineData(0f, -93f)]
    public void SouthYardEastOfTheStripIsOutsideTheBox(float x, float z)
        => Assert.False(ArenaTeamBoxCatalog.Prison.InsideBooth(x, 0f, z, false));

    // The south exit's box (centre (-12.5, -0.42, -99.95), x -14.5 .. -10.5, z -101.95 .. -97.95,
    // from the Fort survey) lies inside the oriented box.
    [Fact]
    public void SouthExitBoxCornersAreInsideTheSouthBox()
    {
        var formation = ArenaTeamBoxCatalog.Prison;
        foreach (float x in new[] { -14.5f, -12.5f, -10.5f })
        foreach (float z in new[] { -101.95f, -99.95f, -97.95f })
            Assert.True(formation.InsideBooth(x, -.42f, z, false), $"({x}, {z})");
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
        ArenaLocationMutator.ValidateParticipantPopulation(clone, "arena_prison", "teamdeathmatch", total);
        Assert.Equal(sourceBefore, JsonSerializer.Serialize(original));
        Assert.Equal(22, clone.SpawnPointParams!.Count());
        foreach (var point in native)
            Assert.Same(point, clone.SpawnPointParams!.Single(p => p.Id == point.Id));
        foreach (var spec in ArenaTeamBoxCatalog.Prison.Points)
        {
            var point = clone.SpawnPointParams!.Single(p => p.Id == spec.Id);
            Assert.NotSame(native[0], point);
            Assert.NotSame(native[0].ColliderParams, point.ColliderParams);
            Assert.Equal(spec.X, point.Position!.Value.X); Assert.Equal(spec.Y, point.Position.Value.Y);
            Assert.Equal(spec.Z, point.Position.Value.Z);
            // Independent of NativeYaw: every authored Fort yaw lies in 0..359.99,
            // where the native Euler equivalent is the authored value itself.
            Assert.InRange(spec.Yaw, 0f, 359.99f);
            Assert.Equal(spec.Yaw, point.Rotation);
            Assert.Equal(new[] { "Player", "Bot", "BotPmc" }, point.Categories);
            Assert.Equal(new[] { spec.Usec ? "Usec" : "Bear" }, point.Sides);
            Assert.Equal("ArenaPrison", point.Infiltration); Assert.Equal("BotZone_Main", point.BotZoneName);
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
        ArenaLocationMutator.ValidateParticipantPopulation(clone, "arena_prison", "domination", 8);
        Assert.Equal(22, clone.SpawnPointParams!.Count());
        Assert.Equal(ArenaTeamBoxCatalog.Prison.Points.Select(p => p.Id).OrderBy(id => id, StringComparer.Ordinal),
            clone.SpawnPointParams!.Where(p => ArenaTeamBoxCatalog.Prison.Owns(p.Id)).Select(p => p.Id!)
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
    [InlineData("foreign-yard")] [InlineData("foreign-railwaystation")]
    public void FinalResponseRejectsChangedMissingAndForeignMarkersWithoutRepair(string fault)
    {
        var map = Map();
        ArenaLocationMutator.Mutate(map, new(), new(), "teamdeathmatch", participants: 8);
        var points = map.SpawnPointParams!.ToList();
        var point = points.Single(p => p.Id == "arena-prison-tdm-v1-north-01");
        switch (fault)
        {
            case "missing": points.Remove(point); break;
            case "unknown": points.Add(point with { Id = "arena-prison-tdm-v1-north-11" }); break;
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
            case "foreign-railwaystation": points.Add(point with { Id = ArenaTeamBoxCatalog.RailwayStation.Points[0].Id }); break;
        }
        map.SpawnPointParams = points;
        string changed = JsonSerializer.Serialize(map);
        Assert.Throws<InvalidOperationException>(() => ArenaLocationMutator.ValidateParticipantPopulation(
            map, "arena_prison", "teamdeathmatch", 8));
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
    [InlineData("arena_yard")] [InlineData("arena_railwaystation")]
    public void ForeignPrivateMarkerCannotEnterTheFortFormation(string foreignMap)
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
            case "id": donor.Id = "arena_prison-bot-core-02"; break;
            case "position-x": donor.Position = new Vector3(5.451f, 4.14f, -45.82f); break;
            case "position-y": donor.Position = new Vector3(5.45f, 4.141f, -45.82f); break;
            case "position-z": donor.Position = new Vector3(5.45f, 4.14f, -45.821f); break;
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
        map.SpawnPointParams = map.SpawnPointParams!.Where(p => p.Id != "arena_prison-bot-core-01").ToList();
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
        Assert.False(ArenaParticipantPolicy.TryResolve("arena_prison", "teamdeathmatch", false, false,
            total, out var selected, out var reason));
        Assert.Null(selected); Assert.False(string.IsNullOrWhiteSpace(reason));
        Assert.Throws<InvalidOperationException>(() => ArenaLocationMutator.Mutate(
            map, new(), new(), "teamdeathmatch", participants: total));
        Assert.Equal(before, JsonSerializer.Serialize(map));
    }
}
