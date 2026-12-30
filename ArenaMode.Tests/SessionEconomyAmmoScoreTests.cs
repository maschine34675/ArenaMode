using System.Text.Json.Nodes;
using ArenaMode.Server.Services;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace ArenaMode.Tests;

/// <summary>
/// The ammunition score the Gun Game ladder and the Arena shops share. The ladder ranked cartridges by it
/// before it became a method of its own, and these tests hold the ladder's ranking to what it was.
/// </summary>
[Collection(ArenaContextSerialCollection.Name)]
public sealed class SessionEconomyAmmoScoreTests
{
    private static readonly MongoId AmmoBase = new("5485a8684bdc2da71d8b4567");
    private static readonly MongoId Weapon = new("d00000000000000000000001");
    private static readonly MongoId Magazine = new("d00000000000000000000002");

    // Penetration, damage, pellets. Ascending by score: 8, 6, 4, 5, 1, 7, 3, 2. Ranked by penetration alone,
    // without the pellet count or with another damage weight, the order of the upper ranks is different.
    private static readonly (string Tpl, int Pen, double Damage, double? Pellets)[] Cartridges =
    [
        ("d10000000000000000000001", 3, 40, 8),     // 86
        ("d10000000000000000000002", 50, 40, 1),    // 110
        ("d10000000000000000000003", 40, 60, null), // 95
        ("d10000000000000000000004", 20, 90, 1),    // 62.5
        ("d10000000000000000000005", 30, 70, 1),    // 77.5
        ("d10000000000000000000006", 10, 100, 1),   // 45
        ("d10000000000000000000007", 37, 55, 0),    // 87.75, a pellet count of 0 counts as one
        ("d10000000000000000000008", 2, 26, null),  // 10.5
    ];

    [Theory]
    [InlineData(36, 100d, null, 97d)]   // one slug
    [InlineData(3, 39d, 8d, 84d)]       // buckshot: the pellets count
    [InlineData(53, 40d, 1d, 116d)]     // armour piercing
    [InlineData(null, null, null, 0d)]
    [InlineData(10, 40d, 0d, 30d)]      // a pellet count of 0 counts as one
    public void TheScoreIsPenetrationTwiceAndAQuarterOfTheWholeDamage(int? penetration, double? damage, double? pellets, double score)
    {
        var properties = new TemplateItemProperties { PenetrationPower = penetration, Damage = damage, ProjectileCount = pellets };

        Assert.Equal(score, ArenaAmmoScore.Of(properties).Value);
    }

    [SkippableFact]
    public void EveryInstalledCartridgeScoresAsTheLadderScoredIt()
    {
        Skip.If(RepoFiles.ItemDatabase == null, "real item database required");

        var items = WeaponPoolFixture.LoadTemplates();
        var checkedRounds = 0;
        foreach (var item in items.Values)
        {
            var p = item.Properties;
            if (p?.Caliber == null || !IsAmmo(items, item))
                continue;

            // The expression LadderGenerator.IndexAmmo held, written out: not a call of the method under test.
            var pen = p.PenetrationPower ?? 0;
            var dmg = p.Damage ?? 0;
            var shots = Math.Max(1d, p.ProjectileCount ?? 1);
            Assert.Equal(pen * 2d + dmg * shots * 0.25d, ArenaAmmoScore.Of(p).Value);
            checkedRounds++;
        }

        // A floor, so that a half-read database cannot pass for "all equal".
        Assert.True(checkedRounds >= 150, $"only {checkedRounds} cartridges were found");
    }

    private static bool IsAmmo(IReadOnlyDictionary<MongoId, TemplateItem> items, TemplateItem item)
    {
        for (var depth = 0; depth < 12; depth++)
        {
            if (item.Parent == AmmoBase)
                return true;
            if (!items.TryGetValue(item.Parent, out var parent))
                return false;
            item = parent;
        }

        return false;
    }

    [Fact]
    public async Task TheLadderRanksCartridgesAsBefore()
    {
        var items = new Dictionary<MongoId, TemplateItem>
        {
            [Weapon] = new()
            {
                Id = Weapon, Name = "test_weapon", Parent = WeaponPoolFixture.WeaponBase,
                Properties = new TemplateItemProperties
                {
                    AmmoCaliber = "CaliberTest",
                    Slots = [new Slot { Name = "mod_magazine" }], Chambers = [], Cartridges = [],
                },
            },
            [Magazine] = new()
            {
                Id = Magazine, Name = "test_magazine", Parent = new MongoId("d20000000000000000000001"),
                Properties = new TemplateItemProperties
                {
                    Cartridges =
                    [
                        new Slot
                        {
                            Name = "cartridges", MaxCount = 30,
                            Properties = new SlotProperties
                            {
                                Filters = [new SlotFilter { Filter = [.. Cartridges.Select(c => new MongoId(c.Tpl))] }],
                            },
                        },
                    ],
                },
            },
        };
        foreach (var (tpl, pen, damage, pellets) in Cartridges)
            items[new MongoId(tpl)] = new TemplateItem
            {
                Id = new MongoId(tpl), Name = "test_round", Parent = AmmoBase,
                Properties = new TemplateItemProperties
                {
                    Caliber = "CaliberTest", PenetrationPower = pen, Damage = damage, ProjectileCount = pellets,
                },
            };

        var preset = new Preset
        {
            Id = new MongoId("d30000000000000000000001"), Name = "test default",
            Parent = new MongoId("d40000000000000000000001"),
            Items =
            [
                new Item { Id = new MongoId("d40000000000000000000001"), Template = Weapon },
                new Item
                {
                    Id = new MongoId("d40000000000000000000002"), Template = Magazine,
                    ParentId = "d40000000000000000000001", SlotId = "mod_magazine",
                },
            ],
        };

        var run = await WeaponPoolFixture.GenerateAsync(items, new Dictionary<MongoId, Preset> { [preset.Id] = preset });

        var entry = Assert.Single(run.Pool);
        // The three rounds below and at the upper quarter of the ranking, weakest first.
        Assert.Equal(
            ["d10000000000000000000001", "d10000000000000000000007", "d10000000000000000000003"],
            entry!["ammoChoices"]!.AsArray().Select(c => c!.GetValue<string>()));
        var loaded = entry["items"]!.AsArray().OfType<JsonObject>()
            .Single(n => n["slotId"]?.GetValue<string>() == "cartridges");
        Assert.Equal("d10000000000000000000003", loaded["_tpl"]!.GetValue<string>());
    }
}
